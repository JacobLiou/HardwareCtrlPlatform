# TASK-006：ResourceScheduler、结果语义与 Audit

- 状态：Pending
- 阶段：Phase A
- 依赖：TASK-005
- 权威上下文：[目标架构](../docs/architecture/架构设计.md)、[Device Runtime Spec](../docs/spec/Device-Runtime.md)

## Intent

在新控制面实现跨驱动资源串行、并行、等待取消、占用可见和统一审计，同时避免超时或断线导致有副作用动作被盲目重试。

## Scope

- 实现通用 ResourceScheduler 与 Lease Owner
- 实现成功、确定失败、取消、超时、结果不确定的调用结果
- 实现包含 RequestId、RunId、NodeId、Actor、DriverVersion 的 Audit
- 增加同资源串行、跨资源并行、取消、Host 故障和敏感字段测试

## Acceptance Criteria

- 同 ResourceKey 严格串行，不同 Key 可并行
- Debug/Flow 的占用来源可查询，Lease 在异常后释放
- 已派发但结果不确定的调用不会被调度器自动重发
- Audit 不记录 Secret 或未脱敏连接参数

## Verification Evidence

Not Run。
