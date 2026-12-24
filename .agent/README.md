# Local Agent Runtime Context

`.agent/` 只保存当前执行的临时上下文，不是 Engineering Truth。

可使用以下本地目录：

- `plans/`：临时计划
- `sessions/`：会话记录
- `traces/`：工具输出和调试轨迹
- `state/`：当前工作状态
- `memory/`：尚未提升为正式知识的经验回忆

除本 README 外，`.agent/` 内容均由根 `.gitignore` 排除。任务结束时：

- 长期决策提升到 `decisions/`
- 工程变更与验证证据提升到 `tasks/`
- 可复用辅助知识提升到 `knowledge/`
- 当前行为契约提升到 `docs/spec/`
- 不把临时 Memory 当作覆盖 PRD、Architecture、ADR 或测试的依据
