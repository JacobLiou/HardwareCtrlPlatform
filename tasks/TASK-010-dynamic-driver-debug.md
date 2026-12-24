# TASK-010：描述驱动的单驱动调试台

- 状态：Completed
- 阶段：Phase B
- 依赖：TASK-009
- 权威上下文：[PM 产品规划](../docs/prd/PM产品规划.md)、[目标架构](../docs/architecture/架构设计.md)

## Intent

让工程师不编写设备专属 UI，即可创建实例、配置连接、调用 Action、读写 Property、观察 Event 和导出诊断。

## Scope

- 根据 Connection/Action/Property Schema 自动生成表单和能力树
- 实现 DebugSession、Resource Lease、Request History、趋势和事件监视
- 接入统一 Generic Invoker、Audit、Timeout、Cancel 和副作用确认
- 支持调试记录导出及“保存为 Flow 节点草稿”的基础数据

## Acceptance Criteria

- 调试台没有 DeviceType 固定面板分支
- 新增结构不同的驱动包无需修改调试 UI
- 生产 Flow 活跃时资源争用可解释，不能无意双发
- Secret 字段遮蔽且不进入日志或导出普通字段

## Verification Evidence

2026-12-24 实际执行：

```text
[x] dotnet test tests/Station.App.Tests/Station.App.Tests.csproj --nologo
    PASS — 29 tests，含 3 个真实外部驱动动态 ViewModel 集成测试
[x] dotnet test tests/Device.Plugin.Runtime.Tests/Device.Plugin.Runtime.Tests.csproj --nologo
    PASS — 47 runtime tests，含 Property Binding/读写与取消语义
[x] pwsh -File scripts/Test-RepoLinks.ps1
    PASS — 209 local links in 76 Markdown files
[x] dotnet build HardwareCtrlTool.sln --nologo
    PASS — 0 warnings, 0 errors
[x] dotnet test HardwareCtrlTool.sln --no-build --nologo
    PASS — 274 passed, 0 failed, 0 skipped
[x] git diff --check / git diff --cached --check
    PASS
[x] 实际启动 WPF App
    PASS — XAML/DI 成功，Simulator.PowerMeter.Driver 进程可查询，随后停止
```

产物：`PluginRuntimeHost`、`PluginDebugViewModel`、`PluginDebugView`、Property Action Binding、动态参数表单和 `Dynamic-Driver-Debug-v0.1.md`。App 新增可见 `Plugin Debug` Tab，支持 Action 执行、Property 读写、Event 监视和 Host/Heartbeat 展示，无设备专属固定面板。
