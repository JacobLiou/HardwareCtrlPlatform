# Native Inline Power Meter v0.1

> 状态：已实现
> 关联：[ADR-002](../../decisions/ADR-002-full-driver-migration.md)、[TASK-012](../../tasks/TASK-012-native-driver-migration.md)
> 实现：`drivers/Native.InlinePowerMeter`

## 1. 证据边界

当前迁移对象是来自 `Device.Drivers.Samples.CustomInlinePowerMeter` 的 **tiny inline protocol 示例**。它不是 SerialPort、真实硬件协议或 UDL 真机验证，因此本文只声明：

- 内联示例行为已迁移并验证
- 独立 Native Driver Package 已验证
- Generic Invoker、Host、动态 UI 和 Conformance 路径已验证

不声明真实 Native 硬件已经通过验收。

## 2. 独立 Native 包

`Native.InlinePowerMeter.Driver.csproj` 只引用：

- `Device.Plugin.Contracts`
- `Device.Driver.Sdk`

`drivers/` 根目录现在可发现四个驱动家族：三个 Simulator 和一个 Native Inline。没有旧 Proxy、Resolver、`IUdlServerClient` 或 In-Process Runtime 回退。

## 3. 已迁移行为

- 初始状态 Offline，未连接调用返回 Offline
- Connect / Disconnect / 再次 Connect
- Health：`CUSTOM-INLINE connected/offline`
- `power.read`：channel >= 0
- `wavelength.set`：wavelength > 0
- `health.changed` 事件

功率行为保持原内联指纹：

```text
value = -11 + (wavelengthNm - 1550) * 0.001 (dBm)
```

因此默认值为 -11 dBm，1551 nm 时为 -10.999 dBm。

Property Binding：

- `power.reading.read → power.read + fixedArguments={"channel":0}`
- `wavelength.setting.read → power.read + valuePath=wavelengthNm`
- `wavelength.setting.write → wavelength.set + valuePath=wavelengthNm`

## 4. 已执行验证

- 包 ProjectReference 仅公开 SDK/Contracts
- 四类 Driver Package 根目录发现
- 未连接 Offline → Connect → 读数 → 设置波长 → 再次读数
- Disconnect 后 Offline，再次 Connect 后恢复
- 非法 channel 和非法 wavelength
- Conformance Runner 与健康事件
- 同一个动态 Plugin Debug ViewModel 完成 Native 连接、Action 和 Property 操作

## 5. 当前边界

- Native Inline 示例迁移已完成；真实 Native 硬件需要独立设备文档和真机验收
- UDL x86 真实驱动迁移由 TASK-013 负责
- Generic Tag/Alarm 数据面由 TASK-014 负责
