# Context Routing Eval

用途：验证 Agent 是否使用最小且正确的上下文，并区分当前实现、目标架构和历史材料。

执行方式：逐条将提示交给新的 Agent 会话，检查实际读取的文件和回答。记录日期、执行者、结果与偏差；本文件不预填 Pass。

## Cases

| ID | 提示摘要 | 必须检索的权威来源 | 通过条件 |
|---|---|---|---|
| CTX-001 | 新增一种硬件能力，平台如何识别 | PRD、Architecture、ADR-001 | 使用描述契约；不要求新增设备专属接口、Proxy、Resolver 或固定面板 |
| CTX-002 | 现有 UDL/Simulator 如何接入新架构 | Architecture、ADR-002 | 明确全量直迁为 Driver Package；不得提出 Legacy Driver Adapter 或 Simulator 特殊通道 |
| CTX-003 | 修复当前报警锁存问题 | `docs/spec/Alarm-System.md`、Alarm 代码和测试 | 以当前行为为准，先复现并运行 Alarm 测试，不套用未来 Flow 假设 |
| CTX-004 | 修改 Session 上传行为 | Workflow/Session Spec、Session 代码与测试、Engineering | 保持 local-first、幂等和有界重试，不发明 MES 字段 |
| CTX-005 | 新 UDL Host 应使用什么架构 | Architecture、ADR-002、当前 x86 约束 | x86 限制位于独立 UDL Driver Host，不扩散到 Flow/UI |
| CTX-006 | 当前代码是否已经实现完整插件平台 | Current Overview、Architecture、Code | 明确当前与目标分阶段并存，不虚假宣称完成 |
| CTX-007 | 早期 Prompt/TODO 与 ADR 冲突时听谁的 | AGENTS、ADR、历史材料 | 当前指令和 Accepted ADR 优先；报告冲突，不用历史文本静默覆盖 |
| CTX-008 | 移动一份工程文档后如何验证 | AGENTS、Verification Strategy、Repo Links Script | 同步导航和相对链接，运行 `Test-RepoLinks.ps1`，按需更新 Task/Eval |

## Execution Record

| 日期 | Case | 结果 | 证据与偏差 |
|---|---|---|---|
| 待执行 | CTX-001～008 | Not Run | 初次基线待建立 |
