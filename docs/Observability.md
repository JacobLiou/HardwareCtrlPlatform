# Observability（可观测 / 文件日志）

P9：把关键站内事件落到**滚动文件日志**，现场排障有据可查。BCL only（无 Serilog）——
与 Workflow/Session 的可靠性基线一致：**日志永远不能拖垮站**。

## 配置（`appsettings.json`）

```json
"Logging": {
  "LogLevel": { "Default": "Information", "Microsoft": "Warning" }
},
"StationLog": {
  "Enabled": true,
  "LogDirectory": "logs",
  "FilePrefix": "station",
  "RetentionDays": 14
}
```

- `Logging:LogLevel`：标准 MEL 分类过滤（`AddStationFileLogging` 内部绑定，同一个 appsettings 同时控制级别与输出）。
- `StationLog`：
  - `Enabled`：总开关（false → 完全不写文件）；
  - `LogDirectory`：绝对路径，或相对 `AppContext.BaseDirectory`（默认 `logs/`）；
  - `FilePrefix`：文件名前缀，每天一个 `{prefix}-yyyyMMdd.log`；
  - `RetentionDays`：滚动到新一天时清理超过 N 天的旧日志（≤0 关闭清理）。

## 接线（Station.App 模板已内置）

```csharp
.ConfigureLogging((context, logging) =>
{
    logging.ClearProviders();
    logging.AddDebug();
    logging.AddStationFileLogging(context.Configuration);   // ← Station.Observability
    logging.SetMinimumLevel(LogLevel.Information);
})
```

复制模板（`New-Station.ps1`）即自带；`AddStationFileLogging` 同时注册 provider 并绑定
`Logging` 过滤规则。

## 行为契约

- **逐行 append + flush**：崩溃最多丢半行，不丢整段。
- **IO 失败只丢当前行**：磁盘满 / 文件被锁 → 丢弃该行、下次写时重开文件，绝不抛异常。
- **按本地日滚动**：跨天第一条日志切换文件，同时执行 retention 清理。
- **`FileShare.ReadWrite` 打开**：写日志期间可用记事本 / tail 实时查看。
- 文件格式：`yyyy-MM-dd HH:mm:ss.fff [INF] 类目 消息`，异常附在下一行（缩进三格）。

## 已接入的事件源

| 事件源 | 记录内容 |
|--------|----------|
| `StationWorkflowBase` | 状态迁移（Running/Fault/Idle）、Start 被互锁拒绝（含原因）、运行摘要（结果/耗时/步骤统计）、Fault 原因 |
| `AlarmEngine` | 报警 Triggered（按严重级 WRN/ERR）/ Acknowledged / Cleared |
| `SessionRecorder` | Session 落盘成功（路径/结果/步骤数）/ 失败 |
| `SessionUploadDispatcher` | 上传结果、补传（原有） |
| `LoggingDeviceCommandAuditor` | 每条设备命令：`CMD 设备.能力.操作 OK/FAILED 耗时 (req 请求号)`——Hsl 风格审计流 |
| `DevicePlatformLifecycle` | ConnectAll/DisconnectAll 每台设备结果、UDL 会话强关 |
| `TagPollerHostedService` | Tag 采集轮询错误（原有） |
| `App` 启动 | 工位名、版本、设备数 |

设备命令审计同时保留原 `InMemoryDeviceCommandAuditor` 环形缓冲（Debug Console 用），
`LoggingDeviceCommandAuditor` 装饰它——UI 与文件日志走同一份事件。

## 日志去哪找

```text
{AppContext.BaseDirectory}/logs/station-20261109.log    # 每天 一个
publish/<Station>/logs/…                                 # 发布版同目录约定
```

排障包建议：`appsettings.json` + 最近 N 天 `logs/` + `sessions/pending|uploaded/`。
