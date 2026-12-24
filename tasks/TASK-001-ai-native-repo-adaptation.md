# TASK-001：AI Native Repo 组织适配

- 状态：Completed
- 日期：2026-12-24
- 决策：[ADR-003](../decisions/ADR-003-ai-native-repository.md)

## Intent

让仓库同时服务人类工程和 Agent 执行，以最小但充分的上下文区分当前行为、目标架构、长期决策、工程变更和验证证据。

## Scope

- 将现有 15 份 docs 文档分类到 context/intention/prd/spec/architecture/design。
- 将早期 Prompts 移到 knowledge/references，并标记为非当前契约。
- 精简 AGENTS.md 为 Operating Contract + Context Router。
- 建立 decisions、tasks、knowledge、evals、verification 和 .agent 边界。
- 新增 `/engineering-workflow` Devin Skill。
- 新增 Markdown 链接检查并接入 CI。
- 不移动 `src/`、`tests/` 项目，不改变设备或工位运行行为。

## Acceptance Criteria

- 所有现有文档保留且只有一个权威位置。
- README、AGENTS、docs 索引、ADR 和 Task 使用可解析相对链接。
- 当前实现与目标架构不再混为同一状态。
- 新架构决策可通过 ADR-001/002 独立检索。
- `.agent/` 临时内容被 Git 忽略，`.agent/README.md` 可入库。
- 链接检查、解决方案构建和测试通过；Agent Eval 覆盖关键路由。

## Verification Evidence

2026-12-24 实际执行：

```text
[x] pwsh -File scripts/Test-RepoLinks.ps1
    PASS — 93 local links in 37 Markdown files
[x] dotnet build HardwareCtrlTool.sln --nologo
    PASS — 0 warnings, 0 errors
[x] dotnet test HardwareCtrlTool.sln --no-build --nologo
    PASS — 201 passed, 0 failed, 0 skipped
[x] git diff --check
    PASS
[x] git diff --cached --check
    PASS
[x] git check-ignore -v .agent/state/example.tmp
    PASS — matched .agent/*; .agent/README.md remains visible to Git
[x] /engineering-workflow
    PASS — Skill discovered and invoked successfully
```

Agent Context Routing Eval 已建立 CTX-001～008 基线案例，尚未在新会话中逐条执行，记录保持 `Not Run`。
