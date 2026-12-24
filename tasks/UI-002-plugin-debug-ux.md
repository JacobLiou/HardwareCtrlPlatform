# UI-002：Plugin Debug 操作体验升级

- 状态：Completed
- 阶段：UI Modernization
- 依赖：UI-001、TASK-014
- 权威上下文：[Dynamic Driver Debug Spec](../docs/spec/Dynamic-Driver-Debug-v0.1.md)

## Intent

在统一设计系统和真实 Tag/Alarm 数据面上，把 Plugin Debug 从“功能可用”升级为“现场工程师愿意使用”的调试工作区，覆盖选择、执行、观察、诊断和排障闭环。

## Scope

- 驱动/实例选择、连接配置向导和能力树搜索/过滤
- Action 工作区：参数分组、即时 Schema 校验、必填提示、错误定位、执行进度和取消反馈
- Property 工作区：读写状态、实时值、质量戳、趋势、写入确认和失败原因
- Event/Alarm/Audit 诊断中心：筛选、时间顺序、RequestId 关联、活动报警确认与 Shelve
- 完整空状态、加载状态、离线状态、错误状态和结果不确定提示
- DebugSession 导出：配置版本、输入输出、事件、错误、Host 信息和脱敏诊断
- 保留动态描述驱动，不为任何设备新增固定面板

## Acceptance Criteria

- 工程师无需阅读代码即可完成选择设备→连接→执行→观察→定位错误的完整路径
- 参数错误在执行前被阻止并定位到具体字段；Timeout/Indeterminate 与普通失败视觉语义不同
- 同一 UI 自动适配当前全部驱动包，不出现 DriverId/DeviceType 专用 XAML 分支
- 趋势仅使用 Good 质量数值数据，Bad/Stale/Unknown 有明确状态提示
- 导出内容不包含 Secret/SecretRef，可由现场排障直接复用
- 真实外部驱动交互测试、键盘操作测试和视觉评审通过

## Verification Evidence

2026-12-24 实际执行：

```text
[x] dotnet test tests/Station.App.Tests/Station.App.Tests.csproj --nologo
    PASS — 45 tests：搜索、参数错误阻断、历史、趋势、驱动切换、Alarm/Audit 和脱敏导出
[x] pwsh -File scripts/Test-RepoLinks.ps1
    PASS — 240 local links in 84 Markdown files
[x] dotnet build HardwareCtrlTool.sln --nologo
    PASS — 0 warnings, 0 errors
[x] dotnet test HardwareCtrlTool.sln --no-build --nologo
    PASS — 316 passed, 0 failed, 0 skipped
[x] git diff --check / git diff --cached --check
    PASS
[x] 实际 WPF-UI 启动、Ctrl+3 切换 Plugin Debug、界面执行 power.read
    PASS — 125% DPI 下显示 Driver/Host/参数/诊断区，执行结果为 Succeeded
```

产物：WPF-UI 4.3.0 FluentWindow/NavigationView/Card、驱动选择、能力搜索、即时参数校验、执行历史、Property 趋势、诊断中心和脱敏导出。修复 DataTemplate 外层 DataContext 与 DI 注册，保留全部真实驱动交互测试。
