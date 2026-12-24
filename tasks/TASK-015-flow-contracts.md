# TASK-015：Flow、Binding、Alias 与 Station Bundle 契约

- 状态：Pending
- 阶段：Phase C
- 依赖：TASK-014
- 权威上下文：[PM 产品规划](../docs/prd/PM产品规划.md)、[目标架构](../docs/architecture/架构设计.md)

## Intent

冻结数据化 Flow、节点、数据绑定、Device Alias、Recipe 和最小 Station Bundle 的表达，使工位可以脱离设备专属 C# Workflow 子类。

## Scope

- 新建 `Station.Flow.Contracts` 与 JSON Schema
- 定义 Start/End/Action/Data/Condition/Wait 等基础节点和版本信息
- 定义 Literal/Recipe/Tag/Event/NodeOutput 数据引用和 Device Alias 绑定
- 通过 ADR 冻结首版 DAG、无任意循环和显式控制节点边界

## Acceptance Criteria

- 一个跨两个驱动的 Flow 可完全以数据表达
- 更换 Device Alias 绑定不修改 Flow 节点结构
- 契约不引用 Driver Host、具体驱动、COM 或 WPF
- 非首版节点、循环和脚本边界有明确拒绝规则

## Verification Evidence

Not Run。
