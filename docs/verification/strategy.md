# Verification Strategy

验证必须证明实际结果，不能用文档声明替代执行证据。根据变更范围选择最小但充分的验证层级。

## 1. Repository and Documentation

适用于文档移动、导航、ADR、Task、Skill 和 Agent 配置变化：

```powershell
pwsh -File scripts/Test-RepoLinks.ps1
git diff --check
```

链接门禁覆盖当前工程文档；本地临时 `.agent/` 和历史 `.cursor/plans/` 不纳入当前链接基线。

要求：

- Markdown 相对链接指向存在的文件或目录
- 文档移动同步更新来源索引和引用
- 当前行为与目标架构没有混述
- Agent 路由变化同步评估 `evals/context-routing.md`

## 2. Code and Project Structure

适用于 `src/`、`tests/`、解决方案、项目引用和工程脚本变化：

```powershell
dotnet build HardwareCtrlTool.sln
dotnet test HardwareCtrlTool.sln
```

Bug 修复优先先建立失败测试；新驱动或 Flow 能力必须增加对应 Conformance/Architecture/Flow 测试。

## 3. Driver and Flow

目标架构实施阶段逐步要求：

- Manifest、Descriptor、Schema 和版本兼容测试
- Remote Endpoint、Heartbeat、Timeout、Cancel、Host 崩溃测试
- Simulator 与真实驱动使用同一 Conformance Contract
- Flow 数据绑定、非法图、资源竞争、Abort/Fault/Reset 和 Session 测试
- 结果不确定时不透明重发有副作用动作

## 4. Real Hardware

真机验证必须记录设备、驱动版本、Station Bundle/Recipe、日期、步骤和实际结果。未执行真机验证时只能报告 Simulator/自动化测试结果。

禁止为了新旧对比，对同一真实设备双发有副作用动作。

## 5. CI Evidence

CI 在 Windows + .NET 8 环境执行：

1. Repository Markdown link check
2. Solution Release build
3. Solution Release tests with coverage collection

Task 完成时记录真实命令和结果。失败或未执行的检查不得标记为通过。
