# Station Flow Runtime / RunContext / NodeTrace v0.1

> 状态：已实现
> 关联：[TASK-017](../../tasks/TASK-017-flow-runtime-mvp.md)、[Station Flow Compiler v0.1](Station-Flow-Compiler-v0.1.md)、[Workflow Trace v0.1](Workflow-Trace-And-Session.md)
> 实现：`Station.Flow`

## 1. Runtime 边界

`FlowRuntime` 只接收不可变 `ExecutionPlan`、独立 `FlowRunContext` 和 Endpoint Resolver。它通过 `GenericInvoker` 调用真实驱动，不读取正在编辑的 Flow，不绕过资源调度。

首版支持顺序：

- Start / End
- Action
- Data
- Condition
- Wait
- Interlock 轨迹门

基础顺序 Runtime 完成后，TASK-019 已通过 `BranchNodeIds`、Join、版本化 SubFlow Resolver 和安全补偿扩展运行能力，详见 [Station Flow Advanced v0.1](Station-Flow-Advanced-v0.1.md)。

## 2. RunContext 与 Binding

`FlowRunContext` 包含：

- RunId、PlanHash、StartedAtUtc、Actor
- Recipe 参数（默认从 ExecutionPlan Recipe Defaults 注入）
- Tag、Event、Secret 的只读访问值
- NodeOutputs 和 Flow Variables

Binding 支持 Literal、Recipe、Tag、Event、NodeOutput、Context、SecretRef，以及显式 ToString/ToNumber/ToBoolean/Json 转换。Action 输出保存为 NodeOutput，OutputBindings 将输出路径写入 Flow Variables。FlowStationWorkflow 按节点 InstanceId 解析 SecretRef，失败/取消/超时节点也保留脱敏 InputText，详见 [Security / Secret / Trust v0.1](Security-Secret-Trust-v0.1.md)。

## 3. NodeTrace

每个节点记录：

- NodeId、Order、Kind、Status
- ActionId、DeviceInstanceId、DriverId、DriverVersion、ResourceKey
- RequestId、StartedAtUtc、CompletedAtUtc、DurationMs
- 脱敏 InputText/OutputText
- ErrorCode、ErrorMessage、Attempt、CompletionCertainty

节点状态：Pending、Running、Succeeded、Failed、Cancelled、Skipped。未选择的 Condition 分支会保留 Skipped 轨迹。

## 4. Workflow 复用

`FlowStationWorkflow : StationWorkflowBase` 将 Runtime 包装为现有 Workflow：

- 成功：回 Idle
- Abort：协作取消，回 Idle
- 未处理失败/超时：进入 Fault
- Reset：Fault 回 Idle
- Action 节点通过 `WorkflowStepRunner` 获得 Timeout、Cancel 和有界 Retry

只有明确失败且 CompletionCertainty=Certain 的结果才可能重试。TimedOut、Indeterminate、Cancelled 或其他 Unknown 结果不默认重试；RetrySafety=NotAllowed 不重试。

节点 Deadline 内的取消、Timeout 或 Indeterminate+Cancelled 会标记为 Timeout/Unknown；外部 Abort 优先保持 Cancelled 语义。

## 5. 已执行验证

- 真实外部 Power Meter + Laser Source 跨 Driver Flow，NodeTrace 含 RequestId、输入输出和资源键
- CorruptReading 导致 Fault，Reset 回 Idle
- Data/NodeOutput/Condition 选择和未选分支 Skipped
- Wait Abort 回 Idle，End 节点 Skipped
- 非法输入在 Endpoint 前拒绝
- Parallel 明确拒绝且不调用设备
- Certain failure 有界重试成功，Indeterminate 不重试
- StepRunner Timeout 进入 Fault，不默认重试
- SecretRef 值不进入 NodeTrace/ErrorMessage
