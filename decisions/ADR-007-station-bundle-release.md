# ADR-007：不可变 Station Bundle Release 与启动时 Plan

> 状态：Accepted
> 关联：[Station Bundle Publishing v0.1](../docs/spec/Station-Bundle-Publishing-v0.1.md)、[TASK-020](../tasks/TASK-020-station-bundle-publishing.md)

## Context

工位需要版本发布和回滚，但不能让 Draft 或后续 Release 改变正在运行的工位行为，也不能让激活失败留下半套配置。

## Decision

1. 发布前必须完成真实 Driver Contract 和 Flow 编译校验。
2. Release 按 StationId/Version 不可变保存，包含 BundleSha256 和每个 PlanHash。
3. 同版本同 Hash 幂等，同版本不同 Hash 拒绝。
4. 激活和回滚前重新校验 Bundle/Plan 文件，失败保留上一完整 Active。
5. 活跃 Run 固定使用启动时 ExecutionPlan，不受后续 Draft/Release 影响。
6. 发布/激活使用原子写入和 Station 级锁，首版不做任意热更新。

## Consequences

- 可审计地发布、回滚和验证 Station Bundle。
- 运行中的工位行为可复现，版本切换边界明确。
- 多实例生产共享版本服务需要后续独立设计，文件版本库不承担分布式一致性承诺。
