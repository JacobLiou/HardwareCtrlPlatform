# App Shell 与工位设计系统 v0.1

> 状态：已实现
> 关联：[UI-001](../../tasks/UI-001-app-shell-design-system.md)、[Dynamic Driver Debug v0.1](Dynamic-Driver-Debug-v0.1.md)
> 实现：`Station.App`

## 1. 设计系统

当前采用 **WPF-UI 4.3.0**，通过 `ui:ThemesDictionary` 和 `ui:ControlsDictionary` 提供 Fluent 视觉与控件。`Themes/DesignSystem.xaml` 仅保留本应用的补充 Token 和兼容样式，不再作为另一套完整 UI 框架。

- 主色、背景、表面、边框、文本层级和状态色
- 字体、字号、间距、圆角、阴影和卡片样式
- Primary/Secondary/Ghost/Danger Button
- TextBox、ComboBox、ListBox、ListView、DataGrid、TabControl、GroupBox
- Title/Section/Caption/Mono 文本样式
- StatusPill、CardBorder、NavigationBorder、DiagnosticsBorder 和 StatusBar

现有页面通过 App.xaml 合并资源后继承这些样式，不新增设备专用视觉分支。

## 2. App Shell 结构

`MainWindow.xaml` 使用 **FluentWindow + NavigationView + Card + DockPanel** 组织工位工作区：

```text
顶部：产品标识、工位标题、系统状态
左侧：Station / Devices / Plugin Debug / Sessions 导航
中间：当前工作区，使用 PageTemplateSelector 切换
底部：可折叠 Diagnostics 面板
最底部：Host、Devices、Tags、Runtime 状态栏
```

`MainShellViewModel` 提供 `StationNavigationItem` 和 `SelectedPage`，现有 ViewModel 不被复制。

Diagnostics 默认展开，可通过 `Hide diagnostics` 收起/展开，不引入新的设备调用路径。

工作区支持 `Ctrl+1/2/3/4` 快捷键切换 Station、Devices、Plugin Debug、Sessions。DataTemplate 从外层 ContentControl 的 DataContext 获取各页面 ViewModel，避免把 `SelectedPage` 枚举误当成页面 DataContext。

## 3. 响应式与 DPI

- 默认窗口：900×550，允许调整大小，最小 800×500
- 使用 DockPanel 分配顶部、导航、工作区、诊断和状态栏，避免内容 DesiredSize 把 Shell 推出窗口
- 工作区禁用横向/纵向扩张，内容在分配区域内显示
- `app.manifest` 启用 `true/pm` 和 `PerMonitorV2`
- 在 125% DPI 环境实际启动并截图确认顶部、导航、诊断和状态栏完整可见

## 4. 已修复的验证问题

- PageTemplateSelector 最初从 Application 查找 Window 资源，已改为从当前控件资源树查找
- 高 DPI 下固定窗口和中间内容 DesiredSize 导致右侧/底部裁切，已改为 DockPanel 与收敛的默认窗口
- 调试期间临时布局日志已移除，临时截图保存在忽略的 `.agent/` 下，不进入仓库

## 5. 验证

- 45 个 Station.App 测试通过，含导航、资源、模板选择器、DPI Manifest 和真实交互测试
- 全量 316 个测试通过，0 失败、0 跳过
- 构建 0 警告、0 错误
- 240 个本地 Markdown 链接通过
- 实际 WPF-UI 启动与 125% DPI 截图验证通过，界面执行 `power.read` 返回 `Succeeded`

## 6. 当前边界

- 本 Task 只建立 App Shell 和设计系统，不替代 UI-002 的操作体验升级；UI-002 已在 [Plugin Debug UX v0.1](Plugin-Debug-UX-v0.1.md) 落地
- Plugin Debug 仍复用现有动态 ViewModel，搜索、即时校验、诊断中心和 DebugSession 导出由 UI-002 实现；真实 Tag/Alarm 数据面已在 TASK-014 接入
- 真实 UDL 硬件数据仍以 TASK-013 的证据边界为准
