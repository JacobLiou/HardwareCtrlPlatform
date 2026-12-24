# 第一个 Simulator Driver Package v0.1

> 状态：已实现
> 关联：[ADR-001](../../decisions/ADR-001-descriptive-device-capabilities.md)、[ADR-002](../../decisions/ADR-002-full-driver-migration.md)、[TASK-009](../../tasks/TASK-009-first-simulator-package.md)
> 实现：`drivers/Simulator.PowerMeter`

## 1. 公开 SDK 边界

`Device.Driver.Sdk` 是外部驱动可依赖的公开托管 SDK，只引用 `Device.Plugin.Contracts`，不引用 `Device.Plugin.Runtime`、Station 或具体设备实现。

公开 SDK 提供：

- Named Pipes 协议与长度前缀帧
- `IDriverImplementation`
- `SdkNamedPipeDriverHost`
- SDK Device Instance、Lifecycle 和 Health DTO

`Device.Driver.Sdk` 与 `Device.Plugin.Contracts` 显式使用 AnyCPU。UDL 的 x86 约束不得传染到公共 SDK。平台内部 `Device.DriverHost` 负责 Remote Endpoint 与进程 Supervisor。

## 2. 独立包结构

```text
drivers/Simulator.PowerMeter/
├── Simulator.PowerMeter.Driver.csproj
├── Simulator.PowerMeter.Driver.manifest.json
├── capabilities.json
├── Program.cs
└── PowerMeterDriver.cs
```

包的 ProjectReference 仅允许：

- `Device.Plugin.Contracts`
- `Device.Driver.Sdk`

Manifest 与 Capability 随包提供，不依赖 docs 示例运行。生产链路为：

```text
GenericInvoker
→ RemoteDriverEndpoint
→ Named Pipes
→ SdkNamedPipeDriverHost
→ PowerMeterDriver
```

没有进程内 Simulator 特殊通道，也没有 Legacy Driver Adapter。

## 3. 已迁移行为

- 默认 1550 nm、-10 dBm
- Connect / Disconnect / Health
- `power.read`：channel >= 0，返回 value/unit/wavelengthNm
- `wavelength.set`：wavelength > 0，并影响后续读数
- `health.changed` 事件及 Payload Schema
- 非法 Action 和非法参数返回明确错误

故障注入通过进程环境变量提供：

| 变量 | 行为 |
|---|---|
| `SIMULATOR_FIXED_DELAY_MS` | 操作前固定延迟 |
| `SIMULATOR_FAIL_NEXT_COUNT` | 接下来 N 次操作返回 DriverError |
| `SIMULATOR_FORCE_OFFLINE` | 操作和健康状态为 Offline |
| `SIMULATOR_CORRUPT_POWER_READING` | 模拟 NaN 坏值 |

JSON 标准数值不能表示 NaN，因此 CorruptReading 明确返回 DriverError 和诊断信息，不发送非法 JSON 数值，也不伪装成有效测量。

## 4. 已执行验证

- 包 ProjectReference 检查：仅公开 SDK/Contracts
- GenericInvoker 全链路：读功率、设置波长、再次读取、Audit
- `health.changed` 事件
- Conformance Runner，无专用控制器时允许不适用项 Skipped
- ForceOffline、FailNext 后恢复、CorruptReading、FixedDelay + Unknown Timeout
- TASK-008 既有 Host 测试保持通过

## 5. 当前边界

- 三类 Simulator 已全部迁移；其余包见 [Remaining Simulator Packages v0.1](Remaining-Simulator-Packages-v0.1.md)
- 动态调试 UI 由 TASK-010 实现
- Property/Event 到统一 Tag/Alarm 的桥接由 TASK-014 实现
