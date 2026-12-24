# UDL Optical Driver Package v0.1

> 状态：自动化实现完成；用户确认阶段验收，真机数据未补充
> 关联：[ADR-002](../../decisions/ADR-002-full-driver-migration.md)、[TASK-013](../../tasks/TASK-013-udl-driver-migration.md)
> 实现：`drivers/Udl.Optical`

## 1. 当前证据边界

已实现独立 x86 UDL Driver Package 和真实外部进程路径，但当前环境没有找到 `set/UDLConfig.xml`，因此：

- stub backend 的自动化测试已通过
- 真实 COM backend 的配置缺失 fail-fast 已验证
- **没有补充真实 UDL 硬件数据证据；TASK-013 按用户阶段验收关闭，后续仍需补充真机证据**

stub 结果不得被解释成真机通过。

## 2. 独立 x86 包

`Udl.Optical.Driver.csproj` 只引用公开 `Device.Plugin.Contracts` 和 `Device.Driver.Sdk`，以及已确认的 `Interop.UDL2_ServerLib.dll`。不引用旧 `Device.Drivers.Udl`、Proxy、Resolver 或 In-Process Runtime。

包内包含：

- `IUdlBackend`：UDL 调用抽象
- `UdlComBackend`：真实 UDL2 COM Session、配置加载、错误读取与 COM 释放
- `StubUdlBackend`：仅用于自动化验证的后端
- `UdlOpticalDriver`：Action、Property、Event 与新结果语义

`drivers/` 根目录现在可发现五个驱动家族。

## 3. 已迁移 COM 行为

- UDL Engine 配置：`set/UDLConfig.xml`
- Power Meter：`GetPower`、`GetWavelength`、`SetWavelength`
- Laser：`SetTLSWavelength`、`SetTLSOutputEnable`
- Optical Switch：`SetSwitchPosition`
- 保留 UDL 光开关端口 `>=0` 的当前行为
- 操作后检查 LastError，映射为 DriverError；COM 异常映射为 CommunicationError
- Disconnect 只改变逻辑状态，不在单设备操作中强关共享 Engine

额外提供描述层能力：

- `health.read` 与 `health.current`
- Laser/Switch 的 `state.read`
- `power.reading` 和 `wavelength.setting` 的 Property Binding
- `health.changed` 事件

## 4. 自动化验证

使用 `UDL_BACKEND=stub` 启动真实外部 x86 进程，已验证：

- 包引用仅公开 SDK/Contracts 和 vendor interop
- 五类 Driver Package 根目录发现
- Power Meter 功率读取、波长设置和再次读取
- Laser 输出状态变化
- Optical Switch 路径变化
- Backend Error → DriverError
- 缺少真实配置 → 明确 FileNotFoundException
- Conformance Runner 与健康事件
- 同一个动态 Plugin Debug ViewModel 操作 UDL Stub

## 5. 真机数据补充项（不阻塞当前阶段）

后续如有条件，建议补充：

1. 可访问的 `set/UDLConfig.xml` 及对应 UDL 设备环境
2. 可执行的设备型号、通道和资源映射
3. 真实 UDL 会话和硬件连接
4. 设备、驱动版本、配置版本、操作步骤和实际结果

TASK-013 已按用户对当前阶段的验收决定关闭，但本文不把自动化 stub 结果写成真机数据验证通过。下一阶段进入 UI-001 与 TASK-014 规划。
