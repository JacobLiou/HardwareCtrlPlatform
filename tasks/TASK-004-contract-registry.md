# TASK-004：Contract 校验与 Registry

- 状态：Pending
- 阶段：Phase A
- 依赖：TASK-003
- 权威上下文：[目标架构](../docs/architecture/架构设计.md)、[ADR-001](../decisions/ADR-001-descriptive-device-capabilities.md)

## Intent

让平台能够加载、严格校验、版本化保存和查询不可变驱动描述，为动态调试和 Flow 编译提供同一能力目录。

## Scope

- 实现 Descriptor Loader、Schema/引用校验、Contract Registry
- 支持按 DriverId、Version、ContractVersion 查询 Action/Property/Event
- 实现参数与返回值的基础 JSON 类型、必填、枚举、数值范围校验
- 增加重复 ID、非法引用、版本冲突和未知必填语义测试

## Acceptance Criteria

- 非法描述整包拒绝，不产生部分注册
- 同版本描述不可原地修改，多版本可并存
- Registry 不引用具体驱动或旧设备运行栈
- 两种不同结构驱动可被发现和查询

## Verification Evidence

Not Run。
