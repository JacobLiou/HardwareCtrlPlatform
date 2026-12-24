# TASK-006：ResourceScheduler、结果语义与 Audit

- 状态：Completed
- 阶段：Phase A
- 依赖：TASK-005
- 权威上下文：[目标架构](../docs/architecture/架构设计.md)、[Device Runtime Spec](../docs/spec/Device-Runtime.md)

## Intent

在新控制面实现跨驱动资源串行、并行、等待取消、占用可见和统一审计，同时避免超时或断线导致有副作用动作被盲目重试。

## Scope

- 实现通用 ResourceScheduler 与 Lease Owner
- 实现成功、确定失败、取消、超时、结果不确定的调用结果
- 实现包含 RequestId、RunId、NodeId、Actor、DriverVersion 的 Audit
- 增加同资源串行、跨资源并行、取消、Host 故障和敏感字段测试

## Acceptance Criteria

- 同 ResourceKey 严格串行，不同 Key 可并行
- Debug/Flow 的占用来源可查询，Lease 在异常后释放
- 已派发但结果不确定的调用不会被调度器自动重发
- Audit 不记录 Secret 或未脱敏连接参数

## Verification Evidence

2026-12-24 实际执行：

```text
[x] dotnet test tests/Device.Plugin.Runtime.Tests/Device.Plugin.Runtime.Tests.csproj --nologo
    PASS — 29 runtime tests，含 Lease、取消、RetryGuard、Audit 与脱敏
[x] pwsh -File scripts/Test-RepoLinks.ps1
    PASS — 192 local links in 71 Markdown files
[x] dotnet build HardwareCtrlTool.sln --nologo
    PASS — 0 warnings, 0 errors
[x] dotnet test HardwareCtrlTool.sln --no-build --nologo
    PASS — 247 passed, 0 failed, 0 skipped
[x] git diff --check / git diff --cached --check
    PASS
```

产物：`ResourceScheduler`、`ResourceLeaseSnapshot`、`RetryGuard`、`ControlOperationAuditEntry`、`InMemoryControlOperationAuditor` 与 `Resource-Scheduling-And-Audit-v0.1.md`。已派发超时/结果不确定禁止自动重试，Audit 支持已知 Secret 和调用方补充敏感值脱敏。
