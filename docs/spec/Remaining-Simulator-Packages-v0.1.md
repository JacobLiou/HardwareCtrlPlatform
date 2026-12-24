# 其余 Simulator Driver Packages v0.1

> 状态：已实现
> 关联：[First Simulator Package v0.1](First-Simulator-Package-v0.1.md)、[Dynamic Driver Debug v0.1](Dynamic-Driver-Debug-v0.1.md)、[TASK-011](../../tasks/TASK-011-remaining-simulators.md)

## 1. 三类 Simulator 已全量迁移

| Driver Package | DriverId | 主要能力 |
|---|---|---|
| `drivers/Simulator.PowerMeter` | `simulator.power-meter` | 功率读取、波长设置、功率/波长 Property、健康事件 |
| `drivers/Simulator.LaserSource` | `simulator.laser-source` | 状态读取、波长设置、输出控制、波长/输出 Property、健康事件 |
| `drivers/Simulator.OpticalSwitch` | `simulator.optical-switch` | 状态读取、路径切换、路径 Property、健康事件 |

`drivers/` 根目录扫描可发现三个独立包，无需修改平台核心、Contract Registry、Generic Invoker 或动态调试 UI。

## 2. Laser Source

Actions：

- `state.read`：返回 wavelengthNm 和 outputEnabled
- `wavelength.set`：波长必须大于 0
- `output.set`：设置布尔输出状态

Property Binding：

- `wavelength.current.read → state.read + valuePath=wavelengthNm`
- `output.current.read → state.read + valuePath=outputEnabled`

动态 UI 已验证布尔和数值参数，不增加 Laser 固定面板。

## 3. Optical Switch

Actions：

- `state.read`：返回当前 inputPort/outputPort
- `path.switch`：切换路径，两个端口必须大于 0，并返回实际路径

Property Binding：

- `path.current.read → state.read`，返回完整路径对象

动态 UI 已验证双端口参数，不增加 OpticalSwitch 固定面板。

## 4. 统一故障注入

两个新增包与 Power Meter 使用相同环境变量：

- `SIMULATOR_FIXED_DELAY_MS`
- `SIMULATOR_FAIL_NEXT_COUNT`
- `SIMULATOR_FORCE_OFFLINE`

已验证：

- ForceOffline 返回 Offline
- FailNext 第一次失败后，后续调用恢复
- FixedDelay 产生 `TimedOut + CompletionUnknown`
- Conformance Runner 在不同 Action/Property 结构下均通过

Power Meter 特有的 `SIMULATOR_CORRUPT_POWER_READING` 仍按 JSON 数值约束映射为 DriverError。

## 5. 当前边界

- 三类 Simulator 已全部迁移到独立 Driver Package，无进程内生产特殊通道
- Native Inline 示例已在 TASK-012 完成迁移，见 [Native Inline Power Meter v0.1](Native-Inline-Power-Meter-v0.1.md)
- UDL x86 真实驱动迁移由 TASK-013 负责
- Generic Tag/Alarm 数据面由 TASK-014 负责
