# 描述驱动的单驱动调试台 v0.1

> 状态：已实现
> 关联：[First Simulator Package v0.1](First-Simulator-Package-v0.1.md)、[TASK-010](../../tasks/TASK-010-dynamic-driver-debug.md)
> 实现：`Station.App` 的 `Plugin Debug` Tab

## 1. 可见功能

App 通过统一 App Shell 提供 `Plugin Debug` 工作区，启动时通过 `PluginRuntimeHost` 启动配置选择的独立 Driver Package。

当前展示和操作：

- DriverId、DriverVersion、DeviceInstanceId
- Host ProcessId、Heartbeat 时间与错误
- Connect / Disconnect / Health
- Action 列表、描述、SideEffect 和动态参数表单
- Execute / Cancel
- Property 列表与 Read / Write
- Event 监视与停止
- Result Status、Completion、耗时、Output 和错误信息
- 驱动/实例选择、能力搜索、即时参数校验、执行历史、Property 质量趋势、Alarm/Audit 诊断中心和脱敏 DebugSession 导出，详见 [Plugin Debug UX v0.1](Plugin-Debug-UX-v0.1.md)

Action 参数由 ValueSchema 生成，支持数值、字符串、布尔、枚举和复杂 JSON 回退；不包含 PowerMeter/Laser/Switch 固定业务面板。

## 2. 配置

```json
"Plugin": {
  "DriverId": "simulator.power-meter",
  "DriverVersion": "1.0.0",
  "InstanceId": "PM-01",
  "StartupTimeoutMs": 5000,
  "ConnectionTimeoutMs": 300,
  "HeartbeatIntervalMs": 200,
  "DebugTimeoutMs": 5000
}
```

可选 `Plugin:PackageRoot` 指定包目录。未配置时优先使用运行目录下的 `drivers/`，开发环境再向上查找解决方案下的 `drivers/`。

`Plugin:ResourceKey` 未配置时使用 InstanceId。多个包或多个版本共存时必须明确 DriverId/DriverVersion。`DebugTimeoutMs` 是 UI 调试 Deadline，与 Action 的 suggestedTimeoutMs 取较大值，避免开发环境负载造成不必要的超时。

## 3. 包入口与部署

入口文件名来自 Manifest `entryPoint + ".exe"`，按顺序解析：

1. 包目录内的 apphost
2. 当前运行目录 apphost
3. 开发态 `bin/Debug/net8.0` 或 `bin/Release/net8.0`

工作目录使用实际 apphost 所在目录。生产发布应采用“独立包目录 + apphost + Manifest + Capability + 依赖文件”的结构，App 不引用具体驱动 ProjectReference。

包扫描只排除包根目录相对路径中的 `bin/obj/.git/.vs`，不会误伤自身位于构建输出目录中的包根。

## 4. Property Action Binding

Property 不新增设备专用协议，而是复用 Generic Invoker 的 Action 主路径：

- `read.actionId`：读取动作
- `write.actionId`：写入动作
- `fixedArguments`：读取时固定参数，例如 `{"channel":0}`
- `valuePath`：从 Action 输出提取属性值，或指定写入参数路径

当前示例：

- `power.reading.read → power.read`
- `wavelength.setting.read → power.read + valuePath=wavelengthNm`
- `wavelength.setting.write → wavelength.set + valuePath=wavelengthNm`

## 5. 已执行验证

- 动态模型：Action/Property 数量和参数重建
- 真实外部驱动：执行 power.read、wavelength.set
- 真实 Property：读取、写入并再次读取 wavelength.setting
- 真实 `health.changed` 事件
- 实际 WPF App 启动：XAML/DI 成功，外部 Driver 进程可查询，随后停止

## 6. 当前边界

- 当前只接入一个实例的调试视图，多实例/工位编排由后续任务实现
- 当前没有可视拖拽 Flow 编辑器
- Secret 动态表单由 TASK-023 的凭据体系完善
- Property/Event 到统一 Tag/Alarm 的桥接已在 TASK-014 实现，见 [Generic Tag Bridge v0.1](Generic-Tag-Bridge-v0.1.md)
- Laser Source 和 Optical Switch 已在 TASK-011 完成迁移，Native Inline 已在 TASK-012 完成迁移；当前调试台支持三类 Simulator、Native Inline 和 UDL stub 包（真实 UDL 验收仍 Blocked）
