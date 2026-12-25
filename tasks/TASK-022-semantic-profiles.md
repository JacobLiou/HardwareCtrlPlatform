# TASK-022：Semantic Profile 与设备替换

- 状态：Completed
- 阶段：Phase D
- 依赖：TASK-021
- 权威上下文：[PM 产品规划](../docs/prd/PM产品规划.md)、[ADR-001](../decisions/ADR-001-descriptive-device-capabilities.md)

## Intent

在通用调用之上建立来自真实设备共性的标准语义，使同能力不同驱动可以通过 Alias 重绑定替换，而不修改 Flow 结构。

## Scope

- 从已有试点沉淀首批最小 Semantic Profile 和版本规则
- 实现标准输入输出、单位、错误和兼容性映射
- 实现替换影响分析和无法映射能力的发布前提示
- 建立至少两个驱动实现承接同一 Flow 的验收

## Acceptance Criteria

- 同一 Flow 重绑定后无节点结构修改
- 单位/Schema/语义不兼容在发布前被阻止或明确告警
- 私有扩展 Action 不被错误宣称为标准可替换能力
- 若缺少真实跨厂商设备，必须记录证据边界，不虚构替换成功

## Verification Evidence

2026-12-25 实际执行：

```text
[x] dotnet test tests/Station.Semantics.Tests/Station.Semantics.Tests.csproj --nologo
    PASS — 7 tests：两个真实 Power Meter 驱动兼容、同 Flow 替换运行、单位/Schema 阻止、私有扩展、发布阻止和 Profile 版本拒绝
[x] pwsh -File scripts/Test-RepoLinks.ps1
    PASS — 298 local links in 97 Markdown files
[x] dotnet build HardwareCtrlTool.sln --nologo
    PASS — 0 warnings, 0 errors
[x] dotnet test HardwareCtrlTool.sln --no-build --nologo
    PASS — 388 passed, 0 failed, 0 skipped
[x] git diff --check / git diff --cached --check
    PASS
```

产物：`Station.Semantics`、SemanticProfileRegistry、SemanticCompatibilityEvaluator、DeviceReplacementPlanner、StationBundle Semantic 告警/阻止、Semantic-Profiles-v0.1.md 和 ADR-009。Simulator 与 Native Inline 已运行同一 Flow，分别为 -10 dBm / -11 dBm，Flow 结构未改变；Native Inline 不是跨厂商真机，未虚构替换成功。
