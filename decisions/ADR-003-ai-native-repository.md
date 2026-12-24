# ADR-003：采用 AI Native 工程知识组织

- 状态：Accepted
- 日期：2026-12-24
- 关联：[工程知识索引](../docs/README.md)、[TASK-001](../tasks/TASK-001-ai-native-repo-adaptation.md)

## Context

仓库已有较完整的代码、测试和文档，但文档平铺、AGENTS.md 内容过重，目标架构与当前行为混杂，缺少独立 ADR、Task、Evaluation 和临时 Agent 上下文边界。Agent 需要从代码和历史对话反向猜测意图。

## Decision

采用以下组织原则：

- `README.md` 是项目入口，`AGENTS.md` 只负责 Agent Operating Contract 与 Context Router。
- `docs/` 分为 context、intention、prd、spec、architecture、design、verification。
- `decisions/` 保存 ADR，`tasks/` 保存工程变更意图与证据，`knowledge/` 保存非最高权威的辅助知识。
- `.agent/` 保存本地临时上下文并忽略入库；长期信息必须提升为文档、ADR、Task、Knowledge 或测试。
- Devin 可复用能力放在 `.devin/skills/`，Agent 路由质量放在 `evals/`。
- 当前行为与目标架构分开陈述；外部动态信息仍由外部 System of Record 维护。

## Consequences

- Agent 能按任务检索最小但充分的上下文。
- 文档移动必须同步相对链接和导航。
- 仓库结构变化必须运行链接检查；Agent 路由变化必须维护 Eval。
- 不追求一次性填满目录，新增内容必须有明确权威边界。

## Verification

- 根目录入口、文档索引、ADR、Task、Knowledge、Eval 和 Skill 均可解析。
- `scripts/Test-RepoLinks.ps1` 在本地与 CI 执行。
- `evals/context-routing.md` 覆盖目标架构、当前行为和历史权威冲突。
