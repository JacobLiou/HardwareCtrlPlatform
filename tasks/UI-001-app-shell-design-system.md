# UI-001：App Shell 与工位设计系统

- 状态：Completed
- 阶段：UI Modernization
- 依赖：TASK-013
- 权威上下文：[PM 产品规划](../docs/prd/PM产品规划.md)、[Dynamic Driver Debug Spec](../docs/spec/Dynamic-Driver-Debug-v0.1.md)

## Intent

先建立统一、专业、可复用的工位 UI 基础，解决当前页面信息层级弱、控件样式不一致、状态反馈不清晰和布局拥挤的问题。此 Task 不扩展设备协议，而是建立后续所有 Station/Plugin/Flow 页面共用的设计系统与 App Shell。

## Scope

- 建立颜色、字体、间距、边框、圆角、阴影、图标和状态语义 Design Tokens
- 统一 Button、TextBox、ComboBox、TabControl、ListBox、DataGrid、GroupBox、Tooltip 样式
- 建立 App Shell：标题/工位状态区、设备/能力导航区、工作区、诊断区、底部 Host/Heartbeat 状态栏
- 统一 StatusLight、AlarmBanner、TrendChart 的视觉语义和加载/空/错误状态
- 建立响应式布局、键盘导航、焦点样式和基本可访问性对比度
- 不引入设备专属 UI 逻辑，不改变现有设备/Plugin 调用路径

## Acceptance Criteria

- 新 App Shell 可承载 Station、Devices、Plugin Debug、Sessions 和后续 Flow 页面
- 所有核心控件只依赖 Design Tokens，不允许页面各自发明颜色/字号/间距
- 在 1024×720、125%/150% DPI 下无关键内容裁切，左右区域可折叠，窄屏下诊断区可隐藏
- 状态颜色不只依赖红绿，兼有文字/图标/状态名称
- 键盘可访问全部主要操作，焦点可见，文本对比度满足基本可读性
- 提供新旧界面截图对比、WPF/XAML 构建和现有 App 测试全部通过

## Verification Evidence

2026-12-24 实际执行：

```text
[x] dotnet test tests/Station.App.Tests/Station.App.Tests.csproj --nologo
    PASS — 39 tests：导航、资源、模板选择器、DPI Manifest 与现有 Plugin 交互
[x] dotnet build HardwareCtrlTool.sln --nologo
    PASS — 0 warnings, 0 errors
[x] dotnet test HardwareCtrlTool.sln --no-build --nologo
    PASS — 302 passed, 0 failed, 0 skipped
[x] pwsh -File scripts/Test-RepoLinks.ps1
    PASS — 229 local links in 82 Markdown files
[x] git diff --check / git diff --cached --check
    PASS
[x] 实际 WPF 启动与 125% DPI 截图验证
    PASS — 顶部状态、左侧导航、工作区、底部诊断面板和状态栏完整可见
```

产物：`Themes/DesignSystem.xaml`、DockPanel `MainWindow`、导航模型、`PageTemplateSelector`、PerMonitorV2 Manifest 和 `App-Shell-Design-System-v0.1.md`。临时布局诊断代码已移除，截图保存在忽略的 `.agent/` 下。
