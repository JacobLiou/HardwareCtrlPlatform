# TASK-011：其余 Simulator 与故障注入迁移

- 状态：Pending
- 阶段：Phase B
- 依赖：TASK-010
- 权威上下文：[ADR-002](../decisions/ADR-002-full-driver-migration.md)、[Device Runtime Spec](../docs/spec/Device-Runtime.md)

## Intent

将 Laser Source、Optical Switch 及全部 Simulator 故障注入能力迁移到新驱动包，证明不同能力结构无需修改平台核心或调试台。

## Scope

- 迁移其余现有 Simulator 的 Descriptor、行为、健康和连接生命周期
- 迁移 FixedDelay、FailNext、ForceOffline、CorruptReading 等故障注入
- 扩展 Conformance Tests 和动态调试回归
- 替换旧 Simulator 自动化基线，不保留进程内生产通道

## Acceptance Criteria

- 所有现有 Simulator 均通过 Remote Driver Endpoint 运行
- 新增 Simulator 不引起平台核心或调试 UI 修改
- 旧故障场景在新包中均可重复验证
- 不同驱动的 Action/Property 结构可共存于 Contract Registry

## Verification Evidence

Not Run。
