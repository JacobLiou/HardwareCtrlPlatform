# TASK-021：Station Studio 与最小生产 HMI

- 状态：Pending
- 阶段：Phase D
- 依赖：TASK-020
- 权威上下文：[PM 产品规划](../docs/prd/PM产品规划.md)

## Intent

让工艺人员通过结构化编辑和基础画布搭建、校验、仿真和发布工位，并让操作员使用最小生产 HMI 运行和排障。

## Scope

- 实现驱动/实例/Alias/Flow/Recipe/Alarm 的 Studio 工作区
- 实现结构化 Flow 编辑器优先，再提供基础节点画布
- 实现发布报告、Simulator 运行和生产 HMI 的 Start/Abort/Reset、步骤、报警、健康与 Session 视图
- 复用动态单驱动调试和 Station.Shell，不实现任意低代码 UI

## Acceptance Criteria

- 新工位主要产物是 Station Bundle，而不是复制 App 和设备专属代码
- 结构化编辑与画布编辑产生同一 Flow Definition/Validation 结果
- HMI 只通过应用服务操作当前活动 Runtime，不包含 COM/驱动知识
- 完整搭建—仿真—发布—生产路径有自动化或明确人工验收证据

## Verification Evidence

Not Run。
