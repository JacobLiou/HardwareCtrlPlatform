# TASK-009：第一个 Simulator 全链路迁移

- 状态：Completed
- 阶段：Phase B
- 依赖：TASK-008
- 权威上下文：[ADR-002](../decisions/ADR-002-full-driver-migration.md)、[目标架构](../docs/architecture/架构设计.md)

## Intent

将现有 Power Meter Simulator 的模拟行为直接迁移为独立 Driver Package，打通安装、发现、连接、调用、事件、审计的端到端闭环。

## Scope

- 编写现有已确认能力的 Descriptor 和 Manifest
- 迁移模拟状态、读功率、波长设置、健康和故障行为
- 直接处理通用 Invoke Request，不构造旧 DeviceCommand
- 建立旧 Simulator 基线与新包 Conformance 的等价测试

## Acceptance Criteria

- 新包无平台内部程序集依赖并运行在 Driver Host
- 所有调用经过 Remote Endpoint，没有进程内 Simulator 特殊通道
- 已确认旧行为在新包中具有等价自动化证据
- 平台核心不包含 Power Meter 专属注册或 UI 分支

## Verification Evidence

2026-12-24 实际执行：

```text
[x] dotnet test tests/Simulator.PowerMeter.Driver.Tests/Simulator.PowerMeter.Driver.Tests.csproj --nologo
    PASS — 7 tests：公开依赖、全链路、Conformance 与全部故障场景
[x] dotnet test tests/Device.DriverHost.Tests/Device.DriverHost.Tests.csproj --nologo
    PASS — 4 个既有 Host 回归测试
[x] pwsh -File scripts/Test-RepoLinks.ps1
    PASS — 206 local links in 75 Markdown files
[x] dotnet build HardwareCtrlTool.sln --nologo
    PASS — 0 warnings, 0 errors
[x] dotnet test HardwareCtrlTool.sln --no-build --nologo
    PASS — 269 passed, 0 failed, 0 skipped
[x] git diff --check / git diff --cached --check
    PASS
```

产物：公开 `Device.Driver.Sdk`、独立 `drivers/Simulator.PowerMeter`、真实外部进程测试与 `First-Simulator-Package-v0.1.md`。包仅引用公开 Contracts/SDK，SDK 与 Contracts 显式 AnyCPU；波长读写、事件、ForceOffline、FailNext、CorruptReading 和 FixedDelay 均验证。
