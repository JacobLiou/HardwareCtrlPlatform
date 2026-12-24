# TASK-022：Semantic Profile 与设备替换

- 状态：Pending
- 阶段：Phase D
- 依赖：TASK-021
- 权威上下文：[PM 产品规划](../docs/prd/PM产品规划.md)、[ADR-001](../decisions/ADR-001-descriptive-device-capabilities.md)

## Intent

在通用调用之上建立来自真实设备共性的标准语义，使同能力不同驱动可以通过 Alias 重绑定替换，而不修改 Flow 结构。

## Scope

- 从已有试点沉淀首批最小 Semantic Profile 和版本规则
- 实现标准输入输出、单位、错误和兼容性映射
- 实现替换影响分析和无法映射能力的发布前提示
- 建立至少两个驱动实现承接同一 Flow 的验收

## Acceptance Criteria

- 同一 Flow 重绑定后无节点结构修改
- 单位/Schema/语义不兼容在发布前被阻止或明确告警
- 私有扩展 Action 不被错误宣称为标准可替换能力
- 若缺少真实跨厂商设备，必须记录证据边界，不虚构替换成功

## Verification Evidence

Not Run。
