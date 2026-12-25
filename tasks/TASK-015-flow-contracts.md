# TASK-015：Flow、Binding、Alias 与 Station Bundle 契约

- 状态：Completed
- 阶段：Phase C
- 依赖：TASK-014
- 权威上下文：[PM 产品规划](../docs/prd/PM产品规划.md)、[目标架构](../docs/architecture/架构设计.md)

## Intent

冻结数据化 Flow、节点、数据绑定、Device Alias、Recipe 和最小 Station Bundle 的表达，使工位可以脱离设备专属 C# Workflow 子类。

## Scope

- 新建 `Station.Flow.Contracts` 与 JSON Schema
- 定义 Start/End/Action/Data/Condition/Wait 等基础节点和版本信息
- 定义 Literal/Recipe/Tag/Event/NodeOutput 数据引用和 Device Alias 绑定
- 通过 ADR 冻结首版 DAG、无任意循环和显式控制节点边界

## Acceptance Criteria

- 一个跨两个驱动的 Flow 可完全以数据表达
- 更换 Device Alias 绑定不修改 Flow 节点结构
- 契约不引用 Driver Host、具体驱动、COM 或 WPF
- 非首版节点、循环和脚本边界有明确拒绝规则

## Verification Evidence

2026-12-24 实际执行：

```text
[x] dotnet test tests/Station.Flow.Contracts.Tests/Station.Flow.Contracts.Tests.csproj --nologo
    PASS — 13 tests：跨驱动 Flow、Alias 换绑、循环、依赖、Secret、驱动锁、SubFlow、Condition、Loader、示例与依赖守卫
[x] pwsh -File scripts/Test-RepoLinks.ps1
    PASS — 249 local links in 86 Markdown files
[x] dotnet build HardwareCtrlTool.sln --nologo
    PASS — 0 warnings, 0 errors
[x] dotnet test HardwareCtrlTool.sln --no-build --nologo
    PASS — 329 passed, 0 failed, 0 skipped
[x] git diff --check / git diff --cached --check
    PASS
```

产物：`Station.Flow.Contracts`、`FlowContractValidator`、`FlowContractLoader`、`station-bundle-v0.1.schema.json`、`station-bundle-minimal.json` 和 ADR-005。首版 DAG/Binding/Alias/StationBundle 已冻结，Compiler/ExecutionPlan/Runtime 留给后续 Task。
