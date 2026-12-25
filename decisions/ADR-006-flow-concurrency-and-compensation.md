# ADR-006：并行资源锁与 Unknown 不自动补偿

> 状态：Accepted
> 关联：[Station Flow Advanced v0.1](../docs/spec/Station-Flow-Advanced-v0.1.md)、[TASK-019](../tasks/TASK-019-advanced-flow-control.md)

## Context

工位需要并行执行不同设备动作，同时保证同资源不并发。失败补偿如果忽略 CompletionCertainty，可能在原动作已成功或结果未知时重复物理动作。

## Decision

1. 不同 ResourceKey 允许真实并行；显式相同 ResourceKey 通过 ResourceScheduler 串行。
2. 未声明的默认资源冲突在编译期拒绝，显式锁必须在 Flow 数据中可见。
3. SubFlow 使用版本化 ExecutionPlan 和父子 Trace，不读取 Draft。
4. 补偿只在策略允许的确定失败/取消路径执行；Unknown 默认不执行补偿，记录 SkippedUnknown。
5. Abort 传播到全部分支，Join 汇总真实分支结果，不把取消伪装成成功。

## Consequences

- 并行提升不同资源吞吐，同时保持同资源串行安全。
- 结果不确定时进入人工/状态核对路径，避免重复物理动作。
- 子流程和补偿可进入 Session/Alarm/Audit 的既有轨迹体系。
