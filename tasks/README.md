# Engineering Tasks

Task 记录一次工程变更的意图、依赖、范围、权威上下文、验收标准和真实验证证据。它不替代 PRD、Spec 或 ADR。

## Serial Execution Rule

- 主任务链严格按编号串行执行；只有当前 Task 为 `In Progress`。
- 当前 Task 的验收与验证证据完成后才能标记 `Completed` 并进入下一条。
- 因真机、外部契约或第三方条件无法完成时标记 `Blocked`，记录原因和替代验证，不得静默跳过。
- 需求或架构变化通过 ADR 更新任务链；不删除历史证据。

## Phase A — 基础契约与统一运行时

| Task | 状态 | 主题 | Gate |
|---|---|---|---|
| [TASK-002](TASK-002-migration-baseline.md) | Completed | 迁移基线与架构守卫 | 基线可验证 |
| [TASK-003](TASK-003-plugin-contracts-v0-1.md) | Completed | 插件描述与调用契约 v0.1 | Contract 冻结 |
| [TASK-004](TASK-004-contract-registry.md) | Completed | Contract 校验与 Registry | 描述可发现 |
| [TASK-005](TASK-005-package-instance-catalog.md) | Completed | Driver Package 与 Device Instance 目录 | 实例可管理 |
| [TASK-006](TASK-006-resource-scheduling-audit.md) | Completed | ResourceScheduler、结果语义与 Audit | 调用可约束 |
| [TASK-007](TASK-007-generic-invoker.md) | Completed | Generic Invoker 与 Conformance Kit | 调用主路径统一 |
| [TASK-008](TASK-008-driver-host-ipc.md) | Completed | Driver Host 与本机 IPC | 外部进程可运行 |

## Phase B — 驱动全量迁移与单驱动调试

| Task | 状态 | 主题 | Gate |
|---|---|---|---|
| [TASK-009](TASK-009-first-simulator-package.md) | Completed | 第一个 Simulator 全链路迁移 | 首个端到端闭环 |
| [TASK-010](TASK-010-dynamic-driver-debug.md) | Completed | 描述驱动的单驱动调试台 | 调试无固定面板 |
| [TASK-011](TASK-011-remaining-simulators.md) | Completed | 其余 Simulator 与故障注入迁移 | Simulator 全迁移 |
| [TASK-012](TASK-012-native-driver-migration.md) | Completed | Native Driver 全量直迁 | Native 新路径 |
| [TASK-013](TASK-013-udl-driver-migration.md) | Completed | UDL x86 Driver Package 全量直迁 | 自动化完成，用户确认验收，真机数据未补充 |
| [UI-001](UI-001-app-shell-design-system.md) | Completed | App Shell 与工位设计系统 | 统一视觉与导航基础 |
| [TASK-014](TASK-014-generic-tag-bridge.md) | Completed | Generic Tag Bridge 与 Alarm 复用 | 数据面统一 |
| [UI-002](UI-002-plugin-debug-ux.md) | Completed | Plugin Debug 操作体验升级 | 现场调试工作区 |

## Phase C — 数据化 Flow 与积木式调度

| Task | 状态 | 主题 | Gate |
|---|---|---|---|
| [TASK-015](TASK-015-flow-contracts.md) | Completed | Flow、Binding、Alias 与 Station Bundle 契约 | Flow 可描述 |
| [TASK-016](TASK-016-flow-compiler.md) | Completed | Flow Validator、Compiler 与 ExecutionPlan | 发布前可校验 |
| [TASK-017](TASK-017-flow-runtime-mvp.md) | Completed | 顺序 Flow Runtime 与 Workflow 复用 | 基础积木可运行 |
| [TASK-018](TASK-018-flow-trace-session.md) | Completed | Flow Trace、Session、Alarm 与跨驱动 MVP | 跨驱动闭环 |
| [TASK-019](TASK-019-advanced-flow-control.md) | Completed | 并行、汇合、子流程与安全补偿 | 调度能力完整 |

## Phase D — 工位产品化与生产加固

| Task | 状态 | 主题 | Gate |
|---|---|---|---|
| [TASK-020](TASK-020-station-bundle-publishing.md) | Completed | Station Bundle 版本发布与回滚 | 工位可版本化 |
| [TASK-021](TASK-021-station-studio.md) | Completed | Station Studio 与最小生产 HMI | 工位可搭建 |
| [TASK-022](TASK-022-semantic-profiles.md) | Completed | Semantic Profile 与设备替换 | 工位可换型 |
| [TASK-023](TASK-023-security-and-signing.md) | Completed | RBAC、Secret、包与配置签名 | 操作可授权 |
| [TASK-024](TASK-024-production-hardening.md) | Pending | 生产恢复、诊断包与认证基线 | 现场可运维 |
| [TASK-025](TASK-025-legacy-retirement.md) | Pending | 旧设备运行栈彻底退役 | 新架构单一路径 |

## Phase E — 开放生态与最终验收

| Task | 状态 | 主题 | Gate |
|---|---|---|---|
| [TASK-026](TASK-026-open-integration-api.md) | Pending | 受控开放 API 与第三方集成 | 系统可集成 |
| [TASK-027](TASK-027-fleet-management.md) | Pending | 多工位监控、分发与回滚 | 多工位可运营 |
| [TASK-028](TASK-028-driver-catalog-certification.md) | Pending | 驱动目录、认证与厂商自助接入 | 生态可扩展 |
| [TASK-029](TASK-029-final-product-acceptance.md) | Pending | 黄金演示、指标与最终产品验收 | 宏大目标验收 |

## Completed Foundation

| Task | 状态 | 主题 |
|---|---|---|
| [TASK-001](TASK-001-ai-native-repo-adaptation.md) | Completed | AI Native Repo 组织适配 |

## Task Template

新任务使用 [TEMPLATE.md](TEMPLATE.md)，编号递增。所有状态必须与实际验证一致。
