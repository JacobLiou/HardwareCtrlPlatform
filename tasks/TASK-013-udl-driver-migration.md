# TASK-013：UDL x86 Driver Package 全量直迁

- 状态：Completed（用户确认当前阶段验收；未补充真机数据）
- 阶段：Phase B
- 依赖：TASK-012
- 权威上下文：[ADR-002](../decisions/ADR-002-full-driver-migration.md)、[当前 UDL 平台](../docs/design/UDL-Device-Platform-README.md)

## Intent

将现有 UDL COM 设备实现迁移到独立 x86 Driver Host，在保留已确认通信行为的同时隔离 COM 位数、生命周期和异常。

## Scope

- 迁移 UDL Engine Session、Power Meter、Laser、Optical Switch 的已确认实现
- 提供 Descriptor、x86 Package、健康、重连和新结果语义
- 直接处理通用 Invoke Request，不构造旧 DeviceCommand
- 完成 Host 崩溃、COM 生命周期和真机验收记录

## Acceptance Criteria

- 主 App 不再直接承载 UDL COM，UDL Host 异常不导致主进程崩溃
- 已确认旧能力在新包中均有 Conformance 或明确真机验证
- 不出现旧 Proxy/Resolver 回退或新旧双写
- 真机不可用时必须标记 Blocked，并仅报告已完成的自动化证据

## Verification Evidence

2026-12-24 自动化验证：

```text
[x] dotnet test tests/Udl.Optical.Driver.Tests/Udl.Optical.Driver.Tests.csproj --nologo
    PASS — 7 tests：公开依赖、五类包发现、UDL 三类行为、Backend Error、Conformance
[x] dotnet test tests/Station.App.Tests/Station.App.Tests.csproj --filter "DynamicModel_UdlStubPowerMeterUsesSamePanel"
    PASS — UDL Stub 动态 UI 的 Action 与 Property 操作
[x] RealComBackend_MissingConfigFailsFastWithExplicitEvidence
    PASS — 缺少 set/UDLConfig.xml 时明确 FileNotFoundException
[x] pwsh -File scripts/Test-RepoLinks.ps1
    PASS — 221 local links in 79 Markdown files
[x] dotnet build HardwareCtrlTool.sln --nologo
    PASS — 0 warnings, 0 errors
[x] dotnet test HardwareCtrlTool.sln --no-build --nologo
    PASS — 297 passed, 0 failed, 0 skipped
[x] git diff --check / git diff --cached --check
    PASS
```

验收记录：自动化验证和用户“当前验证基本 OK”的阶段确认已完成，TASK-013 按用户验收决定关闭。文档没有将其写成 UDL 真机数据验证通过；真机配置、设备/通道数据和会话证据仍未补充，后续如有条件应追加到本 Task 的证据附录。
