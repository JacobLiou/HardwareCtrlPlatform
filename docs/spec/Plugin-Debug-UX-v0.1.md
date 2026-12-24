# Plugin Debug 操作体验升级 v0.1

> 状态：已实现
> 关联：[UI-002](../../tasks/UI-002-plugin-debug-ux.md)、[Dynamic Driver Debug v0.1](Dynamic-Driver-Debug-v0.1.md)、[Generic Tag Bridge v0.1](Generic-Tag-Bridge-v0.1.md)
> 实现：`Station.App` 的 Plugin Debug 工作区

## 1. 选择与发现

当前工作区采用 **WPF-UI 4.3.0** 的 FluentWindow、NavigationView、Card 和主题资源，工作区支持 `Ctrl+1/2/3/4` 快捷键切换。

- `DriverOptions` 来自 Driver Package Catalog，不写死 DriverId
- `Apply Driver` 停止旧 Host、选择 DriverId/DriverVersion/Instance、重新 Attach 并重建能力
- 默认实例按包组合配置映射，UDL 支持 PM/TLS/OSW 三个实例
- `ConnectionText` 根据 ConnectionDescriptor 展示连接参数需求；当前已发布包均无需连接参数

## 2. 能力搜索与参数校验

`SearchText` 同时过滤 Action、Property 和 Event 的 Id、DisplayName、Description。

Action 参数在输入变化和 Execute 前进行 ValueSchema 校验：

- 错误定位到具体字段，显示 `ErrorText`
- 非法参数不调用 Endpoint，也不写执行历史
- 支持数值、布尔、字符串、枚举和复杂 JSON
- `Timeout / Indeterminate / Failed` 通过 Status、Completion 和输出分别展示

## 3. 执行历史与 Property 工作区

- 最近 100 条 Action/Property 执行历史，包含 Operation、Status、Completion、耗时、输出和错误
- Property 展示当前值、质量状态和读写结果
- 只对 Good 且数值有效的样本记录 Trend，最多 60 个样本
- 复用现有 `TrendChart`，不把 Bad/Stale/Unknown 当成有效测量值

## 4. 诊断中心

- Events：启动/停止订阅，保留最近 100 条事件
- Alarms：显示现有 AlarmEngine 的活动报警、Severity 和 Message
- Audit：显示 RequestId、ActionId、Status、ErrorCode、耗时，不包含参数原文
- `Export Debug` 生成 JSON DebugSession，包含 Driver/Host、执行历史、Property、事件、Alarm 和 Audit

导出明确不包含 Secret、SecretRef、连接值、参数原文或驱动原始诊断；字符串错误统一经过脱敏。

## 5. 已执行验证

- SearchText 过滤 Action/Property
- 非法参数在 Endpoint 前被阻断并显示字段错误
- 执行历史和 Good numeric Trend
- Apply Driver 切换到 LaserSource 后重建 Action 并成功执行
- Alarm/Audit 诊断数据与脱敏 DebugSession 导出
- 45 个 Station.App 测试通过，全量回归随后执行
