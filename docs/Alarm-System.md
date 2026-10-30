# Alarm System (P7)

报警定义（Tag 阈值 / 质量触发）→ 锁存 → 确认 → 与 `IWorkflowInterlock` 联动（报警激活时禁止 Start）。
实现在 `Station.Alarms`（仅依赖 `Device.Contracts` + `Station.Workflow`，BCL 纯净）。

## 结构

```text
ITagStore.Changed（poller 推送）──► AlarmEngine
                                    ├─ AlarmDefinition（阈值/质量规则，配置驱动，fail-fast 校验）
                                    ├─ ActiveAlarm（触发时间 / 触发值 / 确认状态 / 条件状态）
                                    └─ AlarmChanged 事件（Triggered / Acknowledged / Cleared）
                                          ├─ MainViewModel → AlarmBanner + 活动报警列表 + Ack 按钮
                                          └─ NoActiveAlarmsInterlock → Start 门控
```

## 报警语义（标准 SCADA 行为）

| 状态转移 | 条件 |
|----------|------|
| 触发 `Triggered` | 条件为真且未激活 → 进入活动列表（未确认） |
| 确认 `Acknowledged` | 操作员 Ack；若条件仍为真 → 保持活动（已确认） |
| 清除 `Cleared` | 条件为假 **且**（已确认 **或** 规则 `Latching=false`） |
| 锁存 | `Latching=true`（默认）：条件消失后报警仍在列表中，直到被确认 |

## 规则类型

- **`Quality`**（默认）：Tag 质量非 Good（Bad / Stale / Unknown）即触发——覆盖断线、超时、坏值。
- **`Threshold`**：数值比较，`Comparator` = `Above`（> High）/ `Below`（< Low）/ `Outside`（[Low, High] 之外）。
  仅在 **Good 质量的数值样本**上评估：坏质量由 Quality 规则负责，NaN 等非数值不触发阈值。

## 配置（`appsettings.json` 的 `Alarms` 段）

```json
"Alarms": {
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
- 配置在首次解析时** fail-fast 校验**（缺 AlarmId / SourceTagId、非法 Kind/Comparator/Severity、
  Threshold 缺边界、AlarmId 重复 → 启动即抛 `InvalidOperationException`）。

## 与 Workflow 联动

```csharp
services.AddAlarmPlatform(configuration);  // 注册引擎 + NoActiveAlarmsInterlock
```

`NoActiveAlarmsInterlock` 自动加入 `IWorkflowInterlock` 集合：任一活动报警（含锁存未确认）且
`BlocksStart=true` 时，`StartAsync` 抛 `WorkflowStartRejectedException`，状态保持 Idle；
UI 橙色互锁条显示原因。确认并等条件恢复后即可重新 Start。

## 分层

```text
Station.App -> Station.Alarms -> Device.Contracts (ITagStore) + Station.Workflow (IWorkflowInterlock)
```

## 刻意不做（后续增量）

- 报警历史落盘 / 上传（先复用 Session 记录；需要时在 SessionRecord 加 Alarms 段）。
- 报警优先级排序、屏蔽（shelving）、急停硬互锁——等有真实工位需求。
- 报警自动转 Workflow Fault 的策略——属工位业务，不放平台。
