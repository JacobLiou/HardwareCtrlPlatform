# TASK-020：Station Bundle 版本发布与回滚

- 状态：Completed
- 阶段：Phase D
- 依赖：TASK-019
- 权威上下文：[目标架构](../docs/architecture/架构设计.md)

## Intent

把设备实例、Alias、驱动锁、Flow、Recipe、Alarm、Tag 和视图组合为可校验、可发布、可激活、可回滚的工位版本。

## Scope

- 实现 Draft/Release/Active 模型、版本锁定和兼容性报告
- 实现发布前完整校验、Simulator 验证、原子激活和失败回滚
- 保证运行中的 Run 继续使用启动时版本
- 保持首版受控停止边界，不实现任意热更新

## Acceptance Criteria

- Release 不可变且包含所有相关版本与哈希
- 不完整或不兼容 Bundle 无法激活
- 激活失败可恢复上一完整版本，不产生半套配置
- 活跃 Run 不受后续 Draft/Release 影响

## Verification Evidence

2026-12-25 实际执行：

```text
[x] dotnet test tests/Station.Bundle.Tests/Station.Bundle.Tests.csproj --nologo
    PASS — 11 tests：不可变 Release、幂等、冲突、篡改拒绝、路径越界、并发发布、兼容性报告、激活失败保留旧版本、启动时 Plan
[x] pwsh -File scripts/Test-RepoLinks.ps1
    PASS — 283 local links in 93 Markdown files
[x] dotnet build HardwareCtrlTool.sln --nologo
    PASS — 0 warnings, 0 errors
[x] dotnet test HardwareCtrlTool.sln --no-build --nologo
    PASS — 374 passed, 0 failed, 0 skipped
[x] git diff --check / git diff --cached --check
    PASS
```

产物：`Station.Bundle`、`StationBundleFileStore`、Release/Active/History、兼容性报告和 ADR-007。发布/激活/回滚均通过真实 Driver Contract Compiler 与 Bundle/Plan 哈希校验；活跃 Run 固定使用启动时 Plan。
