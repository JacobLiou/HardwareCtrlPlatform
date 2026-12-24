# Agent and System Evaluations

`evals/` 保存用于评估 Agent 是否找到正确权威上下文、遵守架构边界并执行正确验证的案例。

当前入口：

- [Context Routing Eval](context-routing.md)：人工可重复的提示、预期来源和通过条件

Eval 与测试分工：

- `tests/`：代码行为的可执行证明
- `docs/verification/`：验证策略和证据要求
- `evals/`：Agent 路由、工作流和系统质量评估

修改 AGENTS、文档分类、ADR 或 Skill 后，应同步更新并执行相关 Eval。未实际执行的案例不得标记 Pass。
