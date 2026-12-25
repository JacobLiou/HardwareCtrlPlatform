# TASK-021：Station Studio 与最小生产 HMI

- 状态：Completed
- 阶段：Phase D
- 依赖：TASK-020
- 权威上下文：[PM 产品规划](../docs/prd/PM产品规划.md)

## Intent

让工艺人员通过结构化编辑和基础画布搭建、校验、仿真和发布工位，并让操作员使用最小生产 HMI 运行和排障。

## Scope

- 实现驱动/实例/Alias/Flow/Recipe/Alarm 的 Studio 工作区
- 实现结构化 Flow 编辑器优先，再提供基础节点画布
- 实现发布报告、Simulator 运行和生产 HMI 的 Start/Abort/Reset、步骤、报警、健康与 Session 视图
- 复用动态单驱动调试和 Station.Shell，不实现任意低代码 UI

## Acceptance Criteria

- 新工位主要产物是 Station Bundle，而不是复制 App 和设备专属代码
- 结构化编辑与画布编辑产生同一 Flow Definition/Validation 结果
- HMI 只通过应用服务操作当前活动 Runtime，不包含 COM/驱动知识
- 完整搭建—仿真—发布—生产路径有自动化或明确人工验收证据

## Verification Evidence

2026-12-25 实际执行：

```text
[x] dotnet test tests/Station.App.Tests/Station.App.Tests.csproj --nologo
    PASS — 52 tests：Production、Studio、结构化/Canvas、运行中版本冻结、Alarm、DriverHost 启停与既有回归
[x] pwsh -File scripts/Test-RepoLinks.ps1
    PASS — 291 local links in 95 Markdown files
[x] dotnet build HardwareCtrlTool.sln --nologo
    PASS — 0 warnings, 0 errors
[x] dotnet test HardwareCtrlTool.sln --no-build --nologo
    PASS — 381 passed, 0 failed, 0 skipped
[x] git diff --check / git diff --cached --check
    PASS
[x] 实际 WPF Production 与 Studio 验证
    PASS — Production Shelve 后 Start 显示 Succeeded；Studio Structured/Canvas/JSON 编辑区可见
```

产物：`ProductionStationViewModel`、`StationStudioViewModel`、`StudioFlowNodeItem`、`ProductionDriverHostManager`、Production/Studio WPF 页面、默认 Active Bundle 和 ADR-008。新工位以 Station Bundle 为产物，生产 HMI 不包含 COM 或设备专属知识。
