# TASK-012：Native Driver 全量直迁

- 状态：Completed
- 阶段：Phase B
- 依赖：TASK-011
- 权威上下文：[ADR-002](../decisions/ADR-002-full-driver-migration.md)、[当前 Native 指南](../docs/design/Adding-Native-Driver.md)

## Intent

将 Native Sample 的设备通信与行为直接迁移为独立 Native Driver Package，验证非 Simulator 驱动也遵循相同插件边界。

## Scope

- 盘点并描述 Native Sample 已确认能力，不虚构真实硬件协议
- 迁移设备实现和参数校验，直接处理通用 Invoke Request
- 删除新路径对旧 Proxy、Resolver、DeviceCommand 的依赖
- 建立 Native Conformance 与必要的真机/非真机证据分类

## Acceptance Criteria

- Native Package 可独立安装、发现、调试和参与 Conformance
- 不经过旧 `IUdlServerClient` 或 In-Process Runtime
- 若样例不代表真实硬件，文档明确证据边界，不声称真机通过
- 平台核心不包含 Native 型号特殊分支

## Verification Evidence

2026-12-24 实际执行：

```text
[x] dotnet test tests/Native.InlinePowerMeter.Driver.Tests/Native.InlinePowerMeter.Driver.Tests.csproj --nologo
    PASS — 5 tests：公开依赖、四类包发现、生命周期、非法参数与 Conformance
[x] dotnet test tests/Station.App.Tests/Station.App.Tests.csproj --nologo
    PASS — 32 tests，含 Native Inline 动态连接/Action/Property 验证
[x] pwsh -File scripts/Test-RepoLinks.ps1
    PASS — 218 local links in 78 Markdown files
[x] dotnet build HardwareCtrlTool.sln --nologo
    PASS — 0 warnings, 0 errors
[x] dotnet test HardwareCtrlTool.sln --no-build --nologo
    PASS — 289 passed, 0 failed, 0 skipped
[x] git diff --check / git diff --cached --check
    PASS
```

产物：`drivers/Native.InlinePowerMeter`、独立 Manifest/Capability 与 `Native-Inline-Power-Meter-v0.1.md`。保持初始 Offline、连接/断开/重连、-11 dBm 指纹和波长行为；动态 UI 与 Simulator 共用。明确内联示例不等于真实 Native 硬件验收。
