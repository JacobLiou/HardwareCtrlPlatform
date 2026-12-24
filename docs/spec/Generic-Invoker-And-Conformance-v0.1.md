# Generic Invoker 与 Driver Conformance Kit v0.1

> 状态：已实现
> 关联：[Plugin Contracts v0.1](Plugin-Contracts-v0.1.md)、[Resource Scheduling and Audit v0.1](Resource-Scheduling-And-Audit-v0.1.md)、[TASK-007](../../tasks/TASK-007-generic-invoker.md)
> 实现项目：`Device.Plugin.Runtime`

## 1. 统一调用主路径

Debug、Tag 和未来 Flow 共用 `GenericInvoker.InvokeAsync`：

```text
Resolve Device Instance
→ Resolve Action Descriptor
→ Validate Arguments
→ Acquire Resource Lease
→ Dispatch Remote Endpoint
→ Validate Result + Output Schema
→ Record Audit
→ Release Resource Lease
```

规则：

- RequestId 为空时由 Invoker 生成，并贯穿 Endpoint 与 Audit
- Action 不存在时返回 NotSupported，不调用 Endpoint
- 参数非法时返回 InvalidArgument，不调用 Endpoint，但仍记录 Audit
- Resource Busy 时不派发动作，返回 Busy
- 成功结果必须是确定完成、无 Error、RequestId 匹配，并通过 Action.Output Schema
- 非成功结果必须包含 Error
- Endpoint 返回空结果、RequestId 不匹配、非法状态或非法时间时返回 InvalidOutput

## 2. 超时与取消语义

| 场景 | 结果 |
|---|---|
| Deadline 在派发前到期 | Failed + Timeout + Certain |
| 等待 Resource 时调用方取消 | Cancelled + Certain，明确未派发 |
| 派发后达到 Deadline | TimedOut + Unknown |
| 派发后调用方取消且驱动未确认 | Indeterminate + Unknown |
| 驱动明确确认取消 | Cancelled + Certain |

Generic Invoker 会给驱动一个短暂的取消确认机会，但不会把未确认的取消当成设备已经停止。Invoker 不自动重试，是否允许重试由 RetryGuard 单独判断。

## 3. Driver Endpoint

生产环境只定义 Remote Endpoint 语义，包括：

- Connect / Disconnect / GetHealth
- Invoke / Cancel
- Event Subscription

平台核心不知道 UDL、Native、Simulator 或第三方设备类型。测试 Fake Endpoint 仅位于测试程序集，不构成生产 Legacy 或进程内 Simulator 通道。

## 4. Conformance Kit

`DriverConformanceRunner` 顺序执行：

1. Discovery：选择只读 Action 作为安全探测
2. Connect / Health
3. 合法 Action 调用
4. 非法参数拒绝
5. 非法输出拒绝与 Audit
6. Timeout + Unknown
7. 驱动确认 Cancel
8. Event Payload Schema 校验
9. Disconnect

`IConformanceEndpointController` 用于在测试驱动中注入非法输出、延迟和取消确认。缺少控制器、Event 或可取消 Action 时，相应检查标记 `Skipped`，不会伪装成 Passed。

`ConformanceValueFactory` 根据 ValueSchema 生成基础合法探测参数，覆盖枚举、必填对象、数值边界、字符串和数组。

## 5. 当前边界

- 已实现进程内 Generic Invoker 主路径和可重复 Conformance Runner
- Remote IPC 与真实 Driver Host 由 TASK-008 实现
- 第一个真实外部 Simulator Driver Package 由 TASK-009 实现
- 动态调试 UI 由 TASK-010 实现，因此当前 App 主界面尚未展示这些内核能力
