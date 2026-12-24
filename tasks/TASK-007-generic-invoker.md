# TASK-007：Generic Invoker 与 Conformance Kit

- 状态：Completed
- 阶段：Phase A
- 依赖：TASK-006
- 权威上下文：[ADR-001](../decisions/ADR-001-descriptive-device-capabilities.md)、[目标架构](../docs/architecture/架构设计.md)

## Intent

建立调试、Tag 和 Flow 共用的唯一设备调用主路径，并提供可重复验证任意驱动契约行为的测试工具。

## Scope

- 实现实例/描述解析、参数校验、资源获取、Endpoint 调用、输出校验、Audit 的 Generic Invoker
- 定义通用 Driver Endpoint，生产环境仅使用 Remote Endpoint
- 建立 Driver Conformance Kit：发现、连接、Action、Property、Event、Timeout、Cancel、非法输出
- 使用 Fake Endpoint 仅做单元测试，不形成生产 Legacy 通道

## Acceptance Criteria

- 不同 Endpoint 对上层只呈现统一调用语义
- 调试和 Flow 可复用同一 Invoker，无设备专属分支
- 输出不符合描述时返回可诊断错误并记录 Audit
- Conformance Kit 能捕获缺失超时、取消和非法 Schema 行为

## Verification Evidence

2026-12-24 实际执行：

```text
[x] dotnet test tests/Device.Plugin.Runtime.Tests/Device.Plugin.Runtime.Tests.csproj --nologo
    PASS — 40 runtime tests，含 Invoker 全路径与 Conformance Runner
[x] pwsh -File scripts/Test-RepoLinks.ps1
    PASS — 196 local links in 72 Markdown files
[x] dotnet build HardwareCtrlTool.sln --nologo
    PASS — 0 warnings, 0 errors
[x] dotnet test HardwareCtrlTool.sln --no-build --nologo
    PASS — 258 passed, 0 failed, 0 skipped
[x] git diff --check / git diff --cached --check
    PASS
```

产物：`IDriverEndpoint`、`GenericInvoker`、`DriverConformanceRunner`、`ConformanceValueFactory` 与 `Generic-Invoker-And-Conformance-v0.1.md`。已验证非法输入/输出、Resource Busy、RequestId 不匹配、Timeout、确认/未确认取消、Event Payload 和 Skipped。Fake Endpoint 仅存在测试程序集。
