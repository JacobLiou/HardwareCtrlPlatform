# Architecture Decision Records

ADR 保存长期有效的决策、原因和影响，不复制完整 PRD 或架构正文。新决策使用递增编号；已接受决策如需改变，应新增 ADR 替代，而不是抹掉历史。

| ADR | 状态 | 决策 |
|---|---|---|
| [ADR-001](ADR-001-descriptive-device-capabilities.md) | Accepted | 设备能力使用描述契约，不依赖设备专属代码接口 |
| [ADR-002](ADR-002-full-driver-migration.md) | Accepted | UDL/Native/Simulator 全量直迁，不设置 Legacy Driver Adapter |
| [ADR-003](ADR-003-ai-native-repository.md) | Accepted | 采用 AI Native 工程知识组织与验证闭环 |
| [ADR-004](ADR-004-named-pipe-driver-ipc.md) | Accepted | 首版 Driver Host 使用 Named Pipes 与长度前缀 JSON |
| [ADR-005](ADR-005-flow-dag-and-binding.md) | Accepted | 首版 Flow 使用 DAG 与声明式 Binding |
| [ADR-006](ADR-006-flow-concurrency-and-compensation.md) | Accepted | 并行资源锁与 Unknown 不自动补偿 |
| [ADR-007](ADR-007-station-bundle-release.md) | Accepted | 不可变 Station Bundle Release 与启动时 Plan |
| [ADR-008](ADR-008-studio-production-separation.md) | Accepted | Studio 编辑与生产运行分离 |
| [ADR-009](ADR-009-semantic-profiles.md) | Accepted | Semantic Profile 只从真实契约派生 |
| [ADR-010](ADR-010-rbac-secret-trust.md) | Accepted | 本地可用生产、最小权限与显式信任边界 |
