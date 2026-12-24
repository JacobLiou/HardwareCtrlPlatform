# TASK-029：黄金演示、指标与最终产品验收

- 状态：Pending
- 阶段：Phase E
- 依赖：TASK-028
- 权威上下文：[PM 产品规划](../docs/prd/PM产品规划.md)、[目标架构](../docs/architecture/架构设计.md)

## Intent

以端到端黄金演示和真实指标验证宏大目标，而不是以模块数量或文档声明代替产品完成。

## Scope

- 执行安装外部驱动、自动识别、单驱动调试、跨驱动 Flow、Simulator 切换、追溯与断网续传的完整演示
- 执行同 Semantic Profile 的设备重绑定和版本回滚
- 评估 Time To First Debug/Station、零代码完成率、驱动复用率、替换改动量和运行可靠性
- 汇总自动化、真机、多工位、第三方和未解决项证据

## Acceptance Criteria

- 新增硬件、修改流程和替换品牌均不修改平台核心
- 调试与生产共用统一 Invoker/Scheduler/Audit/Trace/Session
- 全部关键路径具有可重复验证证据，真机和第三方结果不由 Simulator 冒充
- 产品目标未完成项公开记录并阻止最终“全部完成”结论

## Verification Evidence

Not Run。
