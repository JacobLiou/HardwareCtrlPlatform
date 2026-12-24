# TASK-014：Generic Tag Bridge 与 Alarm 复用

- 状态：Completed
- 阶段：Phase B
- 依赖：TASK-013
- 权威上下文：[目标架构](../docs/architecture/架构设计.md)、[Tag Spec](../docs/spec/Tag-Data-Plane.md)、[Alarm Spec](../docs/spec/Alarm-System.md)

## Intent

把描述式 Property/Event 统一映射到现有 Tag 质量和 Alarm 体系，使新驱动自动获得轮询、事件、报警和趋势能力。

## Scope

- 实现基于 Property Descriptor 的轮询、写入和 Event Subscription
- 复用 ITagStore、Good/Bad/Stale/Unknown 与 AlarmEngine
- 处理断线、非法输出、Schema 失败和事件队列溢出
- 切换新路径，避免旧 CapabilityTagAdapter 重复轮询

## Acceptance Criteria

- 新 Property/Event 不需要修改 C# Tag Adapter
- 现有 Threshold/Quality Alarm、互锁和历史无需设备专属修改即可工作
- 新旧路径不会对同一属性重复采集或写入
- Secret 不进入 Tag Message、Alarm 或日志

## Verification Evidence

2026-12-24 实际执行：

```text
[x] dotnet test tests/Device.Integration.Plugin.Tests/Device.Integration.Plugin.Tests.csproj --nologo
    PASS — 7 tests：Property/Alarm、Event、CompositeWriter、Stale、溢出、Secret、依赖守卫
[x] dotnet test tests/Device.Tags.Tests/Device.Tags.Tests.csproj --nologo
    PASS — 6 tests，含旧 TagPoller Supersede 排除
[x] dotnet test tests/Station.App.Tests/Station.App.Tests.csproj --nologo
    PASS — 40 tests，含 PluginRuntimeHost 启动/停止与 AlarmEngine 集成
[x] pwsh -File scripts/Test-RepoLinks.ps1
    PASS — 234 local links in 83 Markdown files
[x] dotnet build HardwareCtrlTool.sln --nologo
    PASS — 0 warnings, 0 errors
[x] dotnet test HardwareCtrlTool.sln --no-build --nologo
    PASS — 311 passed, 0 failed, 0 skipped
[x] git diff --check / git diff --cached --check
    PASS
```

产物：`Device.Integration.Plugin`、`GenericTagBridge`、`CompositeTagWriter`、`TagPollingExclusions`、`PluginTagBridgeConfiguration` 和 `Generic-Tag-Bridge-v0.1.md`。Property/Event 接入现有 TagStore/AlarmEngine，旧路径不重复采集，事件队列有界，SecretRef 脱敏。
