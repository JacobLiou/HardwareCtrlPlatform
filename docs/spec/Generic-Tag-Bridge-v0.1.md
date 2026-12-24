# Generic Tag Bridge 与 Alarm 复用 v0.1

> 状态：已实现
> 关联：[TASK-014](../../tasks/TASK-014-generic-tag-bridge.md)、[Tag 数据面](Tag-Data-Plane.md)、[Alarm 系统](Alarm-System.md)
> 实现：`Device.Integration.Plugin`

## 1. 分层边界

`Device.Integration.Plugin` 是新旧数据面的集成层，只依赖：

- `Device.Plugin.Runtime`
- `Device.Contracts`

它不会把旧 Device.Client/Server/Simulator 依赖带入公共 Plugin Contracts。`GenericTagBridge` 通过 `GenericInvoker` 和 `IDriverEndpoint` 访问独立驱动，不改变驱动包结构。

## 2. Property 数据面

`Plugin:Tags` 配置字段：

- `TagId`、`PropertyId`
- `Access`：Read / Write / ReadWrite
- `PeriodMs`、`StaleAfterMs`、`TimeoutMs`
- `Unit`、可选 `ValuePath`
- `SupersedeLegacy`

Property 通过描述中的 Action Binding 读写，继续复用 GenericInvoker 的参数校验、资源调度、输出校验和 Audit。对象型读数可用 `ValuePath` 提取，例如 `power.reading → value`。

质量语义：

| 情况 | TagQuality |
|---|---|
| 调用成功且输出符合 Schema | Good |
| 超时或超过成功更新阈值 | Stale |
| 结果不确定 | Unknown |
| Offline、InvalidOutput、DriverError、通信错误等 | Bad |

## 3. Event 数据面

`Plugin:Events` 配置字段：

- `TagId`、`EventId`
- 可选 `ValuePath`
- `Unit`
- `SupersedeLegacy`

Event Payload 按 EventDescriptor 做 Schema 校验。事件采用 100 项有界队列，队列满时发布 Stale 和 dropped 计数，避免无限内存增长。有限事件流正常结束后会重连，不会覆盖最后一次 Good 为错误；真实订阅失败发布 Bad。

## 4. Alarm 复用

Bridge 只发布 `TagSnapshot` 到现有 `ITagStore`。现有 `AlarmEngine` 继续负责：

- Threshold / Quality 规则
- Latching、Acknowledge、Shelve
- ActiveAlarms 和 AlarmChanged
- 历史记录与 Workflow Start interlock

不需要 Plugin 专用 AlarmEngine 或设备专用 Tag Adapter。测试已验证功率数据通过现有 Threshold Alarm 触发。

## 5. 避免重复采集

`SupersedeLegacy=true` 的 TagId 会形成 `TagPollingExclusions`，旧 `TagPollerHostedService` 跳过这些 Tag。Plugin Bridge 接管同一 TagId 后，旧路径不再重复采集。

`CompositeTagWriter` 按 TagId 路由：Plugin 所属 Tag 写入 GenericTagBridge，其余 Tag 继续走旧 TagWriter。

## 6. 生命周期与 Secret

`PluginRuntimeHost` 在 Driver Host 启动后 Attach/Start Bridge，停止时先停止轮询/订阅，再停止 Driver Host。事件订阅先于属性轮询启动，避免启动期订阅被短连接轮询压后。

错误信息经过 `SanitizeMessage`：SecretRef 和标记为 Secret 的连接值替换为 `***`，不进入 Tag Message、Alarm 或日志。

## 7. 已执行验证

- 真实外部 Power Meter：Property Good、Health Event Good、现有 Threshold Alarm
- CompositeTagWriter：Plugin 写入与旧 Tag 委托
- Timeout → Stale
- Event queue overflow → Stale + dropped 计数
- SecretRef 脱敏
- 旧 TagPoller Supersede 排除
- PluginRuntimeHost 启动/停止与 AlarmEngine 集成
- 集成层 ProjectReference 依赖守卫
