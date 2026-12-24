# TASK-008：Driver Host 与本机 IPC

- 状态：Completed
- 阶段：Phase A
- 依赖：TASK-007
- 权威上下文：[目标架构](../docs/architecture/架构设计.md)、[ADR-002](../decisions/ADR-002-full-driver-migration.md)

## Intent

建立真实的外部驱动进程边界，使独立 Driver Package 可以通过统一 Remote Endpoint 被平台发现、调用和监控。

## Scope

- 通过 ADR 冻结首版本机 IPC 与版本化 JSON DTO
- 实现 Driver Host 启动/停止、Handshake、Invoke、Cancel、Event、Heartbeat
- 实现 Host 异常退出、结果不确定、事件背压和受控重启语义
- 支持独立 x86 Host，不将 COM/Native 约束扩散到主控制面

## Acceptance Criteria

- 平台核心与测试驱动无 ProjectReference 依赖
- Host 崩溃不导致主进程崩溃，在途请求结果可解释
- Heartbeat 丢失后停止新派发，恢复不假设物理状态已恢复
- 首版只实现一种 IPC，传输选择有 ADR 和互操作测试

## Verification Evidence

2026-12-24 实际执行：

```text
[x] dotnet test tests/Device.DriverHost.Tests/Device.DriverHost.Tests.csproj --nologo
    PASS — 4 tests：协议帧、真实外部进程生命周期/调用/事件、调用中途崩溃
[x] pwsh -File scripts/Test-RepoLinks.ps1
    PASS — 202 local links in 74 Markdown files
[x] dotnet build HardwareCtrlTool.sln --nologo
    PASS — 0 warnings, 0 errors（首次文件占用重试后单独重跑确认）
[x] dotnet test HardwareCtrlTool.sln --no-build --nologo
    PASS — 262 passed, 0 failed, 0 skipped
[x] git diff --check / git diff --cached --check
    PASS
```

产物：`Device.DriverHost`、`NamedPipeDriverHost`、`RemoteDriverEndpoint`、`DriverHostSupervisor`、真实 x86 `Device.DriverHost.TestDriver`、ADR-004 与 `Driver-Host-IPC-v0.1.md`。普通请求一连接一响应，事件独立长连接，部分帧写入后也按可能已派发处理。
