# Alarm System (P7 + P10)

报警定义（Tag 阈值 / 质量触发）→ 锁存 → 确认 → 屏蔽（shelving）→ 历史与频次统计，
与 `IWorkflowInterlock` 联动（报警激活时禁止 Start）。
实现在 `Station.Alarms`（仅依赖 `Device.Contracts` + `Station.Workflow`，BCL 纯净）。

## 结构

```text
ITagStore.Changed（poller 推送）──► AlarmEngine
                                    ├─ AlarmDefinition（阈值/质量规则，配置驱动，fail-fast 校验）
                                    ├─ ActiveAlarm（触发时间 / 触发值 / 确认状态 / 条件状态）
                                    ├─ ShelvedAlarm（屏蔽中：原因 / 到期时间，惰性过期）
                                    └─ AlarmChanged 事件（Triggered / Acknowledged / Cleared / Shelved / Unshelved）
                                          ├─ AlarmHistoryRecorder → IAlarmHistoryStore（JSONL 历史）
                                          ├─ MainViewModel → AlarmBanner + 活动报警列表 + Ack/Shelve 按钮 + 历史列表
                                          └─ NoActiveAlarmsInterlock → Start 门控
```

## 报警语义（标准 SCADA 行为）

| 状态转移 | 条件 |
|----------|------|
| 触发 `Triggered` | 条件为真且未激活 → 进入活动列表（未确认） |
| 确认 `Acknowledged` | 操作员 Ack；若条件仍为真 → 保持活动（已确认） |
| 清除 `Cleared` | 条件为假 **且**（已确认 **或** 规则 `Latching=false`） |
| 锁存 | `Latching=true`（默认）：条件消失后报警仍在列表中，直到被确认 |
| 屏蔽 `Shelved` | `TryShelve(alarmId, duration, reason)`：活动实例移出列表，规则在屏蔽期内**完全不评估**（不触发、不记历史） |
| 解除 `Unshelved` | 手动 `TryUnshelve` 或到期（惰性：下一次 Evaluate / IsShelved 检查时）。解除后立即用当前 Tag 值重评估，条件仍真 → 马上重新触发 |

屏蔽是**维护动作**（换传感器期间防刷屏），不是静默丢弃：Shelve/Unshelve 事件本身进历史与文件日志；
屏蔽的报警不参与 `NoActiveAlarmsInterlock`（等同条件不满足）。

## 规则类型

- **`Quality`**（默认）：Tag 质量非 Good（Bad / Stale / Unknown）即触发——覆盖断线、超时、坏值。
- **`Threshold`**：数值比较，`Comparator` = `Above`（> High）/ `Below`（< Low）/ `Outside`（[Low, High] 之外）。
  仅在 **Good 质量的数值样本**上评估：坏质量由 Quality 规则负责，NaN 等非数值不触发阈值。

## 配置（`appsettings.json` 的 `Alarms` 段）

```json
"Alarms": {
  "History": {
    "Enabled": true,
    "RootDirectory": "alarms",
    "MaxEntries": 1000,
    "RetentionDays": 30
  },
  "Entries": [
    {
      "AlarmId": "PM-01.Power.OutOfRange",
      "SourceTagId": "PM-01.Power",
      "Kind": "Threshold", "Comparator": "Outside",
      "Low": -40, "High": 0,
      "Severity": "Error",
      "Message": "PM-01 power outside -40..0 dBm"
    },
    {
      "AlarmId": "PM-01.State.Quality",
      "SourceTagId": "PM-01.State",
      "Kind": "Quality",
      "Severity": "Warning",
      "Latching": false, "BlocksStart": false
    }
  ]
}
```

- `Severity`：`Warning` | `Error`（决定横幅颜色与列表状态灯）。
- `BlocksStart`（默认 true）：活动期间是否通过互锁禁止 Start；低级别报警可设 false 只提示不联锁。
- `Latching`（默认 true）：见上表。
- `Alarms:History`（P10）：报警历史持久化。
  - `Enabled`：总开关（false → 只查内存，不落盘）；
  - `RootDirectory`：默认 `{AppContext.BaseDirectory}/alarms`；
  - `MaxEntries`：内存查询窗口（默认 1000，文件始终保留全量）；
  - `RetentionDays`：按天滚动清理旧文件（默认 30 天）。
- 配置在首次解析时** fail-fast 校验**（缺 AlarmId / SourceTagId、非法 Kind/Comparator/Severity、
  Threshold 缺边界、AlarmId 重复 → 启动即抛 `InvalidOperationException`）。

## 报警历史（P10）

```text
AlarmEngine.AlarmChanged ──► AlarmHistoryRecorder ──► JsonlAlarmHistoryStore
                                                        ├─ 内存窗口（MaxEntries，最新在前查询）
                                                        └─ {root}/alarm-history-yyyyMMdd.jsonl
                                                           （append + flush 每行；IO 失败丢文件行不丢内存；重启回放最近 N 条）
```

- `AlarmEvent`：EventId / AlarmId / SourceTagId / Severity / EventKind / TimestampUtc / Detail——
  自包含（含规则上下文），重启回放后仍可独立展示。
- 查询：`Query(new AlarmHistoryQuery { FromUtc, ToUtc, AlarmId, EventKind, MaxCount })`，最新在前。
- 频次统计：`GetStatistics(n)` → 按 Triggered 计数分组（维护优先级信号），UI 显示 Top 3。
- UI：首页 `Alarm History` 区（时间 / 事件 / AlarmId / 严重度 / 详情）+ `Shelved: … until HH:mm:ss`。

## 与 Workflow 联动

```csharp
services.AddAlarmPlatform(configuration);  // 引擎 + 历史 + NoActiveAlarmsInterlock
```

`NoActiveAlarmsInterlock` 自动加入 `IWorkflowInterlock` 集合：任一活动报警（含锁存未确认）且
`BlocksStart=true` 时，`StartAsync` 抛 `WorkflowStartRejectedException`，状态保持 Idle；
UI 橙色互锁条显示原因。确认并等条件恢复后即可重新 Start；屏蔽中的报警不参与门控。

## 分层

```text
Station.App -> Station.Alarms -> Device.Contracts (ITagStore) + Station.Workflow (IWorkflowInterlock)
```

## 刻意不做（后续增量）

- 报警历史上传到 MES（本地 JSONL 先行；需要时在 SessionRecord 加 Alarms 段）。
- 报警优先级排序、急停硬互锁——等有真实工位需求。
- 报警自动转 Workflow Fault 的策略——属工位业务，不放平台。
