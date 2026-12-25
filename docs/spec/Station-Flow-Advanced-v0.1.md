# Parallel / Join / SubFlow / Compensation v0.1

> 状态：已实现
> 关联：[TASK-019](../../tasks/TASK-019-advanced-flow-control.md)、[Station Flow Runtime v0.1](Station-Flow-Runtime-v0.1.md)、[ADR-006](../../decisions/ADR-006-flow-concurrency-and-compensation.md)
> 实现：`Station.Flow`

## 1. Parallel 与 Join

`BranchNodeIds` 声明并行分支，`DependsOn` 声明 Join 前驱。Parallel 节点只负责分支调度，Join 节点负责等待并汇总结果。

- 分支使用有界并发（默认最大 4）
- 分支独立记录 NodeTrace
- 任一分支失败，Join 记录 Failed 和失败原因
- Abort 传播到全部分支，Join 不再继续执行
- 无 BranchNodeIds 的 Parallel 节点作为 Join/屏障使用

Compiler 将 BranchNodeIds 纳入 DAG，拒绝重复分支、未知分支和非法图。

## 2. ResourceKey 锁

- 不同 ResourceKey 可真实并行执行
- 显式声明相同 ResourceKey 的 Action 通过现有 ResourceScheduler 串行，不会并发执行
- 未显式声明的默认资源冲突在编译期拒绝
- 资源锁同时覆盖原 Action 和 Compensation Action

测试使用并发计数验证：不同 Key 最大并发大于 1，同 Key 最大并发为 1。

## 3. SubFlow

`FlowRuntime` 通过 `Func<string,string,ExecutionPlan?>` 解析指定 FlowId/Version：

- 子流程使用独立 RunContext，并继承 Recipe、Tag、Event、Secret 和 Actor
- 检测直接和间接 SubFlow 循环
- 子流程变量通过 OutputBindings 映射到父流程
- 子节点 Trace 使用 `parentNodeId/childNodeId` 和 `ParentNodeId`
- `SessionRecord.Context` 记录 SubFlowId/Version，SessionStepRecord 保留 ParentNodeId

## 4. 安全补偿

`FlowCompensation` 声明补偿设备、Action、输入绑定和策略：

- `OnFailure`：仅对明确失败且 CompletionCertainty=Certain 的结果执行
- `OnCancel`：只有显式开启才对确定取消执行
- `OnUnknown`：默认 false，Unknown 不执行补偿，记录 `SkippedUnknown`
- 补偿有独立 RequestId、输入 Schema 校验和 NodeTrace 字段
- 不根据“原动作可能成功”自动重复物理动作
- 补偿失败保留原始错误，不伪装为补偿成功

## 5. 当前边界

- Parallel 分支以声明的节点为调度单位，不自动展开任意子图并行
- SubFlow 只解析已发布 ExecutionPlan，不读取正在编辑的 Draft
- Unknown 需要人工/状态核对路径，不能通过补偿自动掩盖
- 并行节点结果、Session 和 Alarm 继续复用现有数据面，不创建旁路记录器
