# TASK-011：其余 Simulator 与故障注入迁移

- 状态：Completed
- 阶段：Phase B
- 依赖：TASK-010
- 权威上下文：[ADR-002](../decisions/ADR-002-full-driver-migration.md)、[Device Runtime Spec](../docs/spec/Device-Runtime.md)

## Intent

将 Laser Source、Optical Switch 及全部 Simulator 故障注入能力迁移到新驱动包，证明不同能力结构无需修改平台核心或调试台。

## Scope

- 迁移其余现有 Simulator 的 Descriptor、行为、健康和连接生命周期
- 迁移 FixedDelay、FailNext、ForceOffline、CorruptReading 等故障注入
- 扩展 Conformance Tests 和动态调试回归
- 替换旧 Simulator 自动化基线，不保留进程内生产通道

## Acceptance Criteria

- 所有现有 Simulator 均通过 Remote Driver Endpoint 运行
- 新增 Simulator 不引起平台核心或调试 UI 修改
- 旧故障场景在新包中均可重复验证
- 不同驱动的 Action/Property 结构可共存于 Contract Registry

## Verification Evidence

2026-12-24 实际执行：

```text
[x] dotnet test tests/Simulator.Remaining.Driver.Tests/Simulator.Remaining.Driver.Tests.csproj --nologo
    PASS — 7 tests：公开依赖、多包发现、Laser/Switch、Conformance 与故障恢复
[x] dotnet test tests/Station.App.Tests/Station.App.Tests.csproj --nologo
    PASS — 31 tests，新增 Laser 布尔参数与 Switch 双端口动态 UI 验证
[x] pwsh -File scripts/Test-RepoLinks.ps1
    PASS — 214 local links in 77 Markdown files
[x] dotnet build HardwareCtrlTool.sln --nologo
    PASS — 0 warnings, 0 errors
[x] dotnet test HardwareCtrlTool.sln --no-build --nologo
    PASS — 283 passed, 0 failed, 0 skipped
[x] git diff --check / git diff --cached --check
    PASS
```

产物：`drivers/Simulator.LaserSource`、`drivers/Simulator.OpticalSwitch`、多包发现与 `Remaining-Simulator-Packages-v0.1.md`。三类 Simulator 全部独立迁移，FixedDelay/FailNext/ForceOffline 均验证；动态 UI 无需新增设备面板。
