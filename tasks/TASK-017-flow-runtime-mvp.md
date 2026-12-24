# TASK-017：顺序 Flow Runtime 与 Workflow 复用

- 状态：Pending
- 阶段：Phase C
- 依赖：TASK-016
- 权威上下文：[Workflow Spec](../docs/spec/Workflow-Trace-And-Session.md)、[目标架构](../docs/architecture/架构设计.md)

## Intent

执行不可变 ExecutionPlan，并通过 FlowStationWorkflow 复用现有 Start、Abort、Reset、互锁、超时和基础轨迹能力。

## Scope

- 实现 RunContext、节点输出、Recipe/Tag/NodeOutput 数据绑定
- 实现 Start/End/Action/Data/Condition/Wait 的顺序执行
- 通过 WorkflowStepRunner 实现节点 Timeout、Cancel、有界 Retry
- 实现 FlowStationWorkflow，保持 Idle/Running/Fault 语义

## Acceptance Criteria

- 无设备专属 Workflow C# 子类即可执行一条数据化 Flow
- Abort 协作取消回 Idle，未处理异常/超时进入 Fault，Reset 回 Idle
- 结果不确定的动作不被默认重试
- 修改 Flow 数据而不重新编译平台即可改变执行顺序或参数

## Verification Evidence

Not Run。
