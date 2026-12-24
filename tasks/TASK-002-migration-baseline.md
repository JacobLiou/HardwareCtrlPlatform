# TASK-002：迁移基线与架构守卫

- 状态：Completed
- 阶段：Phase A
- 依赖：TASK-001
- 权威上下文：[目标架构](../docs/architecture/架构设计.md)、[ADR-002](../decisions/ADR-002-full-driver-migration.md)

## Intent

建立可执行的迁移起点，防止后续新控制面重新依赖旧 Client/Server、具体驱动或 Legacy Adapter，并形成现有驱动与 Simulator 的迁移清单。

## Scope

- 记录当前解决方案、测试基线和现有 UDL/Native/Simulator 能力清单
- 建立自动架构守卫，约束未来 `Device.Plugin.*` 与 `Station.Flow.*` 项目依赖
- 检查生产源码中不存在 Legacy Driver Adapter 和旧路径回退设计
- 修正架构文档中残留的 Legacy 回归表述
- 不改变现有设备运行行为

## Acceptance Criteria

- 基线清单覆盖现有三个 Simulator、Native Sample 和 UDL Capability
- 架构守卫在当前基线通过，并能对新增越界 ProjectReference/类型失败
- 架构文档不再要求旧能力通过 Legacy Adapter 回归
- 链接检查、构建和全部测试通过

## Verification Evidence

2026-12-24 实际执行：

```text
[x] dotnet test tests/Platform.Architecture.Tests/Platform.Architecture.Tests.csproj --nologo
    PASS — 6 architecture guard tests，含越界引用与 Legacy Adapter 自验证
[x] pwsh -File scripts/Test-RepoLinks.ps1
    PASS — 174 local links in 67 Markdown files
[x] dotnet build HardwareCtrlTool.sln --nologo
    PASS — 0 warnings, 0 errors
[x] dotnet test HardwareCtrlTool.sln --no-build --nologo
    PASS — 201 legacy tests；与上方 6 个架构守卫共同构成 207 项基线
```

产物：`docs/verification/migration-baseline.md`、`tests/Platform.Architecture.Tests`，并修正架构守卫中的 Legacy 回归表述。
