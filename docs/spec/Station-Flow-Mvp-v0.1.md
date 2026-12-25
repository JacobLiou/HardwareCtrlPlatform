# Golden Flow / Session / Alarm 跨驱动 MVP v0.1

> 状态：已实现
> 关联：[TASK-018](../../tasks/TASK-018-flow-trace-session.md)、[Station Flow Runtime v0.1](Station-Flow-Runtime-v0.1.md)、[Workflow Trace v0.1](Workflow-Trace-And-Session.md)
> 验证：`FlowGoldenMvpTests`

## 1. Golden Flow

首个跨驱动工位闭环由两个独立 Driver Package 组成：

```text
Power Meter: power.read
  → Power Meter: wavelength.set
  → Laser Source: output.set
```

Flow 通过 DeviceAlias、GenericInvoker 和 ExecutionPlan 运行，没有设备专属 Workflow C# 子类。

## 2. Alarm 与互锁

Generic Tag Bridge 将 `power.reading` 发布为 `PM-01.Power`。现有 `AlarmEngine` 根据 Threshold 产生 `PowerHigh`，`NoActiveAlarmsInterlock` 拒绝下一次 Workflow Start。

验证路径：

1. 第一次 Golden Flow Completed 并保存 Session。
2. Generic Tag 触发 PowerHigh。
3. 第二次 Start 被 `WorkflowStartRejectedException` 拒绝。
4. `TryShelve(PowerHigh)` 后再次运行成功。

Alarm 主逻辑、Shelve 和互锁完全复用现有实现。

## 3. Session 上下文与去重

`FlowSessionRecordFactory` 只创建一个 `SessionRecorder`，通过 `StepRecordsProvider` 和 `ContextProvider` 注入 Flow 信息，不重复订阅 `RunCompleted`。

`SessionRecord.Context` 包含：

- `flow.id`、`flow.version`、`flow.planHash`
- `station.bundle.version`
- `device.{Alias}.instanceId`
- `driver.{Alias}.id`、`driver.{Alias}.version`
- `recipe.{RecipeId}.version`

`SessionStepRecord` 增加可选 NodeId、ActionId、DriverId、DriverVersion、RequestId、Completion、InputText、OutputText、ResourceKey。旧 Session JSON 仍兼容。

每个 Run 只生成一份完整 Session，包含 Start/End/Action/Data/Wait 等 Flow 节点，而不只包含 WorkflowStepRunner 的 Action 子集。

## 4. 结果与上传历史

已验证：

- Completed：Session.Result=Completed，含完整节点上下文
- Aborted：Abort 后 Session.Result=Aborted，未选/后续节点 Skipped
- Faulted：异常后 Session.Result=Faulted，Reset 回 Idle
- 两次运行产生两条记录，不产生重复订阅记录
- `FileUploadGateway` 手动补传两条 pending Session
- pending 清空、uploaded 文件存在、History 返回两条 Uploaded 记录

FileUploadGateway 只是可检查的文件网关，不声称 MES/TAS 已接通，也不把未执行的上传标记为成功。

## 5. 当前边界

- Golden MVP 使用顺序 Flow；Parallel/SubFlow/补偿已在 TASK-019 扩展，见 [Station Flow Advanced v0.1](Station-Flow-Advanced-v0.1.md)
- 生产接入应复用同一 `FlowSessionRecordFactory` 组合方式，避免同时创建多个 Recorder
- 真实 MES 上传需独立 `IUploadGateway` 配置与真实证据
