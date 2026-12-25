# ADR-008：Studio 编辑与生产运行分离

> 状态：Accepted
> 关联：[Station Studio HMI v0.1](../docs/spec/Station-Studio-HMI-v0.1.md)、[TASK-021](../tasks/TASK-021-station-studio.md)

## Context

工艺人员需要编辑和发布工位，但编辑中的 Draft 不能改变正在运行的生产行为。HMI 也不能直接依赖 COM、驱动或设备专属 UI。

## Decision

1. Studio 的 Structured、Canvas 和 JSON 只编辑 Draft，统一经过同一个 Validator/Compiler。
2. 生产 HMI 只操作 Active ExecutionPlan，不包含 COM 或设备专属知识。
3. 发布/激活与运行解耦：运行中收到新版本只排队，当前 Run 完成后才重新加载。
4. 生产运行通过应用服务和 ProductionDriverHostManager 操作 Endpoint，不复制驱动控制逻辑。
5. 生产 Session、Alarm、Trace 复用现有数据面，不建立旁路记录器。

## Consequences

- 新工位主要产物是 Station Bundle，而不是复制 App 或设备专属代码。
- 编辑、发布和生产行为可分别验证，运行中的版本可复现。
- 生产 HMI 可以复用任意符合描述的 Driver Package。
