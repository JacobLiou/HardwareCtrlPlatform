# Semantic Profile 与设备替换 v0.1

> 状态：已实现
> 关联：[TASK-022](../../tasks/TASK-022-semantic-profiles.md)、[ADR-009](../../decisions/ADR-009-semantic-profiles.md)
> 实现：`Station.Semantics`

## 1. 首批 Profile 边界

首批只从已确认试点契约派生：

- `optical.power-meter@0.1`
- `optical.laser-source@0.1`

这些 Profile 不代表覆盖全行业，也不虚构其他厂商的设备能力。

Power Meter 替换使用两个真实独立包：

- `simulator.power-meter@1.0.0`
- `native.inline-power-meter@1.0.0`

Native Inline 是已确认的 inline protocol 示例，不是跨厂商真实硬件，因此本 Task 不宣称跨厂商真机替换已验证。Laser Source 当前只有一个已验证实现，第二实现尚未建立。

## 2. Profile 与驱动映射

`SemanticProfileDefinition` 从真实 Capability Document 派生：

- 标准 Action/Property/Event
- 输入输出 ValueSchema、单位、SideEffect、RetrySafety
- PropertyAccess
- 错误映射和 Unknown 语义

`SemanticDriverMapping` 将标准语义映射到具体 DriverId/DriverVersion、ActionId/PropertyId/EventId、错误码和可选 Conversion。

`SemanticCompatibilityEvaluator` 校验：

- 标准映射是否存在
- Schema 类型、嵌套属性、枚举、范围、必填字段
- 单位是否一致
- RetrySafety 是否兼容
- 输出 Nullable 和必填输出是否满足
- Property 读写权限
- 私有扩展是否被误标为标准可替换能力

## 3. 替换影响分析

`DeviceReplacementPlanner.Analyze` 返回：

- 当前/目标 Instance
- SemanticProfile 和目标兼容性报告
- FlowStructureHash 与 UpdatedFlowStructureHash
- 可应用的 UpdatedBundle（仅修改 Alias 绑定）
- 错误、告警和私有扩展列表

只有兼容时才生成 UpdatedBundle。缺少 SemanticProfile、未知 Profile、未知目标实例、单位不兼容或 Schema 不兼容都会阻止替换。

## 4. 发布前提示

`StationBundleFileStore` 可注入 `SemanticProfileRegistry`：

- 有 Profile 的 Alias：映射错误阻止发布并抛出 `StationBundleCompatibilityException`
- 没有 Profile 的 Alias：保留明确告警，不把兼容性当作已验证事实
- 私有扩展：单独列出，不冒充标准替换能力，也不无条件阻止兼容替换

`StationBundlePublication.Warnings` 和 `StationBundleCompatibilityReport.Warnings` 保留这些提示，Studio 的 Compatibility 区域可展示。

## 5. 已执行替换验证

同一 Flow 已在两个真实独立 Power Meter 驱动上运行：

- Simulator 返回 `-10 dBm`
- Native Inline 返回 `-11 dBm`
- NodeId、ActionId、FlowStructureHash 不变
- Native Inline 先 Connect 后完成同一 Flow

另外验证：

- 单位不兼容阻止替换和发布
- 缺少 SemanticProfile 阻止替换
- 未知 Profile Version 阻止替换
- 私有 Action 单独标记为非标准扩展
- 两个驱动的默认 SemanticCompatibilityReport 均 Compatible

## 6. 当前边界

- 尚未建立跨厂商真实硬件替换证据，不能外推到真实生产换型
- 其他设备类型、更多驱动和更复杂单位换算需要后续真实契约和证据
- Profile 不是设备能力的替代品，仍以 Driver Capability Document 和运行时结果为准
