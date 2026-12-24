# Resource Scheduling、RetryGuard 与 Audit v0.1

> 状态：已实现
> 关联：[目标架构](../architecture/架构设计.md)、[TASK-006](../../tasks/TASK-006-resource-scheduling-audit.md)
> 实现项目：`Device.Plugin.Runtime`

## 1. Resource Lease

`ResourceScheduler.AcquireAsync` 要求：

- ResourceKey
- OwnerId / Caller
- 可选 RequestId
- 可选 WaitTimeout

行为：

- 同一 ResourceKey 同时只有一个活动 Lease
- 不同 ResourceKey 可并行持有 Lease
- 活动快照包含 ResourceKey、OwnerId、Caller、RequestId 和取得时间
- Dispose 幂等，释放占用并允许后续调用
- 等待超时抛出 ResourceBusyException，包含请求者和当前占用者
- 调用方取消不会释放其他 Owner 的 Lease

## 2. RetryGuard

自动重试与资源调度分离。只有以下条件全部满足时才允许：

1. Action 的 `retrySafety` 明确允许当前情况
2. 结果不是 Success 或已确认 Cancelled
3. `completion=certain`
4. `beforeDispatchOnly` 时请求尚未派发
5. `allowed` 时结果为明确 Failed

以下情况一律禁止自动重试：

- `completion=unknown`
- `status=indeterminate`
- `status=timedOut`
- `retrySafety=notAllowed`

平台停止等待不代表设备侧动作停止。

## 3. Control Operation Audit

Audit 字段包括：

- Timestamp / RequestId / DurationMs
- DeviceInstanceId / DeviceAlias / ResourceKey / ActionId
- DriverId / DriverVersion
- Caller / RunId / NodeId / Actor
- Status / Completion / ErrorCode / 脱敏 Message

默认不包含：

- Action Arguments
- ConnectionValues
- SecretReferences
- 未处理的 DriverDiagnostic 原文

Audit Factory 会脱敏当前实例已知的 Secret 参数值和 SecretRef。调用方还可以传入本次解析得到的额外敏感值，供 Secret Broker 复用同一脱敏路径。驱动仍必须避免在错误中输出凭据。

`InMemoryControlOperationAuditor` 使用有界环形缓冲，默认保留最近 200 条并按最新在前返回。

## 4. 当前边界

- ResourceScheduler 不直接执行设备动作，也不自动重试
- Generic Invoker 在 TASK-007 将 Lease、Endpoint、Schema 校验和 Audit 串成统一主路径
- Host 崩溃后的在途结果由 Remote Endpoint 标记为 Unknown/Indeterminate
