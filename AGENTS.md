# HardwareCtrlPlatform — Agent Operating Contract

本文件是 **Agent 工作合同与上下文路由器**，不是项目百科全书。先按任务读取最小但充分的权威上下文，再修改代码或文档。

## 1. 仓库状态：当前实现与目标架构并存

- **当前实现**：.NET 8、WPF (`net8.0-windows`)、CommunityToolkit.Mvvm、Microsoft.Extensions.Hosting；现有 UDL2 COM 宿主固定 **x86**。
- **当前代码**仍包含强类型 Capability、进程内 Device Runtime 和可复制 `Station.App` 模板。
- **目标架构**：独立 Driver Package + 描述式能力契约 + Generic Invoker + Driver Host + 数据化 Flow + Station Bundle。
- 目标架构尚未全部实现。不得把规划文档中的未来能力描述为当前代码事实。

目标决策入口：

- [PM 产品规划](docs/prd/PM产品规划.md)
- [目标架构设计](docs/architecture/架构设计.md)
- [当前实现总览](docs/context/overview.md)

## 2. Context Authority

发生冲突时不得自行猜测，应报告冲突并请求确认。默认优先级：

```text
Current Human Instruction
→ Accepted ADR / Approved PRD / Approved Specification
→ Target Architecture
→ Current Task
→ Current Code + Executable Tests（当前行为事实）
→ Supporting Knowledge
→ Historical Documents / Agent Memory / Conversation
```

使用规则：

- 判断**目标态**：优先 PRD、Architecture、ADR。
- 判断**当前行为**：优先当前 Spec、代码和可执行测试。
- `knowledge/references/`、`docs/intention/继续TODO.md`、`.cursor/plans/` 仅作历史参考。
- `.cursor/rules/` 是兼容上下文；与当前 PRD/ADR 冲突时，不得用它恢复旧目标或引入 Legacy Driver Adapter。

## 3. 硬规则

1. **不发明契约**：不得编造 UDL ProgID、设备命令、MES 字段或外部协议。未知时使用 Simulator/占位契约并明确待确认项。
2. **能力描述化**：新硬件能力不得要求平台新增设备专属代码接口、Proxy、Resolver 分支或固定 DeviceType 面板。
3. **驱动全量直迁**：现有 UDL、Native、Simulator 全部迁移为独立 Driver Package；不设置 Legacy Driver Adapter，不保留进程内 Simulator 特殊通道。
4. **公共服务复用**：优先复用 Workflow、Alarm、Session、Upload、Observability，不因设备插件化重写这些可靠能力。
5. **当前分层**：现有 `Station.App` 不直接引用具体驱动；View/ViewModel 不包含 COM。UDL/COM 只存在当前 `Device.Drivers.*` 或其迁移后的独立包内。
6. **运行语义**：当前 Workflow 使用 `StationWorkflowBase` / `WorkflowStepRunner`；Abort 协作取消 → Idle，超时/异常 → Fault，Reset → Idle。结果不确定时禁止透明重发有副作用动作。
7. **本地优先**：Session 本地先存再上传；重试必须有界；日志和 Secret 不得泄露敏感信息。
8. **配置边界**：当前配置启动时冻结，编辑后重启；目标 Station Bundle 采用受控发布，不默认支持任意热更新。
9. **新 AI 配置**：Devin 配置与 Skills 放在 `.devin/`；`.cursor/` 仅保留兼容，不作为新配置写入位置。
10. **文档可追溯**：产品决策变化时更新 PRD/Architecture 和对应 ADR；工程变更使用 `tasks/`；移动文档时同步链接和导航。

## 4. Context Router

| 任务需要 | 首选位置 |
|---|---|
| 项目背景、当前模块、当前技术栈 | [docs/context](docs/context/) |
| WHY、历史演进、目标与边界 | [docs/intention](docs/intention/)、[docs/prd](docs/prd/) |
| 当前系统行为、配置、错误、Tag、Alarm、Session 契约 | [docs/spec](docs/spec/) |
| 目标系统边界、插件与 Flow 架构 | [docs/architecture](docs/architecture/) |
| 当前实现指南、工程化、调试与迁移设计 | [docs/design](docs/design/) |
| 已接受决策及原因 | [decisions](decisions/) |
| 当前工程变更意图、范围与验收 | [tasks](tasks/) |
| 辅助知识与历史输入 | [knowledge](knowledge/) |
| 验证策略与证据要求 | [docs/verification](docs/verification/)、[tests](tests/)、[evals](evals/) |
| 当前执行计划、临时状态、工具输出 | `.agent/`（不入库、非权威） |

完整知识索引见 [docs/README.md](docs/README.md)。

## 5. Agent Execution Loop

多步骤工程任务使用 `/engineering-workflow` Skill，并遵循：

```text
Understand → Retrieve → Plan → Execute → Verify → Learn → Remember
```

要求：

1. 先明确任务是当前行为修复还是目标架构建设。
2. 修改前读取相关 Spec/ADR/Task 和邻近代码、测试。
3. Bug 优先增加可复现的失败测试，再修复。
4. 不通过复制文档制造多个权威源；跨目录使用相对链接。
5. 临时计划、Session Trace 放 `.agent/`；长期决策提升为 ADR，辅助经验提升为 Knowledge。
6. 未经明确要求不 push、不重写 Git 历史、不删除历史证据。

## 6. Verification

文档、链接或仓库结构变化：

```powershell
pwsh -File scripts/Test-RepoLinks.ps1
```

代码或项目结构变化：

```powershell
dotnet build HardwareCtrlTool.sln
dotnet test HardwareCtrlTool.sln
```

完成前必须：

- 执行与变更范围相匹配的验证并报告真实结果
- 检查 Markdown 相对链接、文档导航和 ProjectReference
- 代码变化增加或更新可执行测试；Agent 路由变化更新 `evals/context-routing.md`
- 不声称未执行的真机验证已经通过

## 7. Runtime 与 Memory

- `.agent/plans|sessions|traces|state|memory/` 是本地临时上下文，Git 忽略，不是 Engineering Truth。
- 外部 Jira/Wiki/SharePoint/M365 继续由对应 System of Record 持有，需要时通过 MCP/API/Search 获取，不在 Repo 复制动态状态。
- 只有应随 Commit 恢复的信息进入 `docs/`、`decisions/`、`tasks/`、`knowledge/`、`src/`、`tests/` 或 `evals/`。
