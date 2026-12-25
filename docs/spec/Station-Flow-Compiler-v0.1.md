# Station Flow Compiler 与 ExecutionPlan v0.1

> 状态：已实现
> 关联：[TASK-016](../../tasks/TASK-016-flow-compiler.md)、[Station Flow Contracts v0.1](Station-Flow-Contracts-v0.1.md)、[ADR-005](../../decisions/ADR-005-flow-dag-and-binding.md)
> 实现：`Station.Flow`

## 1. 编译边界

`FlowCompiler` 接收 `StationBundle` 和外部 Driver Contract Resolver，输出不可变 `ExecutionPlan`。Resolver 只提供 `DriverCapabilityDocument`，Compiler 不加载 Driver Host、不启动驱动、不引用 COM 或 WPF。

支持：

- `Compile`：编译指定 FlowId/Version
- `CompileAll`：编译 Bundle 中全部 Flow，分别生成 Plan

任何 Bundle、图、驱动或 Binding 错误都会聚合到 `FlowCompileException`，不会返回半有效计划。

## 2. 已解析的 ExecutionPlan

每个 Plan 包含：

- StationId、StationBundleVersion、FlowId、FlowVersion、EntryNodeId
- 按稳定拓扑顺序排列的 ExecutionNode 和 Order
- ResolvedDeviceBinding：Alias、InstanceId、DriverId、DriverVersion、ResourceKey、ManifestSha256
- ResolvedActionDescriptor：ActionId、SideEffect、Input/Output Schema、SuggestedTimeoutMs、RetrySafety
- ResolvedBinding：Source、SourcePath、Source/Target Schema、Conversion 和 Literal/DefaultValue
- DriverPackageLock 和 Recipe 参数
- 64 位十六进制 PlanHash

Plan 不包含 Secret、SecretRef 值、连接值、进程引用或驱动实例。

## 3. 驱动与 Action 校验

- 每个 Alias 必须解析到实例和匹配的 DriverPackageLock
- DriverId/DriverVersion/ContractVersion 必须与锁定契约一致
- ActionId 必须存在于真实 Capability Document
- Action 必填输入必须由静态 Input 或 Binding 提供
- 静态 Input 按 Schema 校验 required、类型、枚举、范围、对象字段和数组
- OutputBindings 必须指向 Action Output Schema 中的真实路径
- NodeOutput 必须引用同 Flow 中已解析 Action 的输出路径

## 4. Binding 类型与单位

- 相同类型或 Integer → Number 可直接绑定
- `ToNumber`：允许数值或字符串到数值
- `ToString`：允许到字符串
- `ToBoolean`：允许字符串或布尔到布尔
- `Json`：显式 JSON 转换
- 其他隐式类型转换拒绝
- 源和目标单位不一致始终拒绝，不进行隐式单位换算

## 5. 稳定拓扑与资源冲突

- Next/True/False 控制边与 DependsOn 前驱边统一建图
- Kahn 拓扑排序，以原始节点顺序作为同层稳定排序依据
- 相同 ResourceKey 的两个 Action 若没有可达的先后关系，则报告未声明并行冲突
- 有明确先后关系的同资源 Action 可以复用资源键

## 6. PlanHash 与不可变性

PlanHash 对完整 Plan（PlanHash 字段置空）进行确定性 JSON 序列化后计算 SHA-256。相同 Bundle、Driver Contract 和图产生相同 PlanHash；FlowId 或内容变化会改变 PlanHash。编译不会修改源 Bundle。

## 7. 当前边界

- 本 Task 不执行 ExecutionPlan，不生成 RunContext 或 NodeTrace
- SubFlow 在 Compiler 中解析引用，嵌套执行由 Runtime/Advanced 负责
- 并行运行、重试幂等和副作用执行由 [Station Flow Advanced v0.1](Station-Flow-Advanced-v0.1.md) 与 Runtime 负责
- Driver Contract Resolver 属于组合根职责，不属于 Compiler 内部设备发现逻辑
