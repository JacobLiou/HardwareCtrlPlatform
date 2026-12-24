# 驱动迁移基线

> 建立日期：2026-12-24  
> 关联任务：[TASK-002](../../tasks/TASK-002-migration-baseline.md)  
> 证据边界：以下来自当前代码与自动化测试，不代表 UDL 真机验收已经通过。

## 1. 解决方案基线

- 当前解决方案：`HardwareCtrlTool.sln`
- 当前实现：.NET 8、WPF、进程内 Device Runtime、强类型 Capability
- 当前 UDL COM 宿主：x86
- 基线构建：0 warning / 0 error
- 基线测试：201 passed / 0 failed / 0 skipped
- 目标约束：现有驱动和 Simulator 全量直迁为独立 Driver Package，不设置 Legacy Driver Adapter

## 2. Simulator 迁移清单

| 当前实现 | 已确认行为 | 参数/状态基线 | 迁移验证重点 |
|---|---|---|---|
| `SimulatedPowerMeter` | Health、Connect/Disconnect/Reconnect、ReadPower、SetWavelength | 默认 1550 nm、-10 dBm；channel >= 0；wavelength > 0；测试可设置功率 | 单位 dBm、波长关联、非法参数、离线、坏值 |
| `SimulatedLaserSource` | Health、生命周期、SetWavelength、SetOutput | 默认 1550 nm、Output=false；wavelength > 0 | 状态可观察、非法参数、离线和输出切换 |
| `SimulatedOpticalSwitch` | Health、生命周期、SwitchTo | 默认 1→1；input/output **必须 > 0** | 路径可观察、非法端口、离线行为 |

共同故障注入基线：

- `Enabled`
- `FixedDelayMs`
- `FailNextCount`
- `ForceOffline`
- `CorruptPowerReading`

迁移后所有 Simulator 必须通过 Remote Driver Endpoint 调用，不能保留进程内生产特殊通道。

## 3. Native Sample 迁移清单

| 当前实现 | 已确认行为 | 证据边界 |
|---|---|---|
| `CustomInlinePowerMeter` | Connect/Disconnect/Reconnect、Health、ReadPower、SetWavelength；channel >= 0；wavelength > 0；功率为 `-11 + (wavelengthNm - 1550) * 0.001` dBm | 当前是“tiny inline protocol”示例，不是 SerialPort 或真实硬件证明；不得宣称真机通过 |

## 4. UDL 迁移清单

| 当前实现 | 已确认行为 | 迁移验证重点 |
|---|---|---|
| `UdlComPowerMeter` | UDL Session 生命周期、Health、ReadPower、SetWavelength | x86 Host、通道解析、UDL 错误解码、功率和波长读取 |
| `UdlComLaserSource` | UDL Session 生命周期、Health、SetWavelength、SetOutput | x86 Host、通道解析、输出副作用和错误诊断 |
| `UdlComOpticalSwitch` | UDL Session 生命周期、Health、SwitchTo | x86 Host、设备索引、路径副作用和错误诊断 |

### 已发现的行为差异

- Simulator 光开关要求 input/output **大于 0**。
- 当前 UDL 光开关实现接受 input/output **大于等于 0**。

迁移时必须保留并明确验证各驱动已确认行为，或由人另行决定契约变更；不得为了表面统一而静默修改设备语义。

## 5. 退役清单

只有对应新 Driver Package 完成一致性与必要真机验证后，才能退役：

- 旧 Capability Proxies / `CapabilityProxyFactory`
- `IUdlServerClient` / `InMemoryUdlServerClient`
- `DeviceRegistry` / `InProcessDeviceRuntime`
- `IDeviceDriverResolver` / `CompositeDriverResolver`
- 旧 `CapabilityTagAdapter`
- 固定 DeviceType 调试面板
- 旧设备栈专属结构测试

## 6. 当前验证边界

- 已有自动化测试覆盖当前进程内实现，可作为迁移行为基线。
- 当前没有在本任务中执行新的 UDL 真机验证。
- 后续 TASK-013 必须单独记录真实设备、驱动版本、步骤和结果；真机不可用时应阻塞对应验收。
