# Station Flow / Binding / Alias / Bundle 契约 v0.1

> 状态：已实现
> 关联：[TASK-015](../../tasks/TASK-015-flow-contracts.md)、[ADR-005](../../decisions/ADR-005-flow-dag-and-binding.md)
> 实现：`Station.Flow.Contracts`

## 1. 边界

`Station.Flow.Contracts` 只依赖 BCL 和 `Device.Plugin.Contracts`，不引用 Driver Host、具体驱动、COM、旧 Device.Client/Server 或 WPF。

本 Task 交付可校验、可发布的描述，不交付 Flow Runtime、ExecutionPlan、Compiler 或 UI 编辑器。

## 2. 首版 Flow 图

- `Start`：入口节点，必须存在 `EntryNodeId`
- `End`：终止节点，不允许 `NextNodeId`
- `Action`：通过 `DeviceAlias + ActionId` 调用设备
- `Data`：仅允许 `Assign/Convert/Select/Add/Subtract/Multiply/Divide/ToString/ToNumber`
- `Condition`：仅允许预定义比较和布尔/空值判断，必须声明 True/False 后续节点
- `Wait`：正整数 `DurationMs`
- `Parallel`：通过 `DependsOn` 表达至少两个前驱的汇合
- `Interlock`：必须声明 `ResourceKey`
- `SubFlow`：只能引用 Bundle 中另一个版本的 Flow，不允许自引用

首版是 DAG，不允许任意循环、任意脚本或隐式控制跳转。`DependsOn` 表示前驱依赖，不是当前节点的出边；`NextNodeId/TrueNextNodeId/FalseNextNodeId` 表示后续控制边。

## 3. Binding 数据源

| Source | 必填语义 |
|---|---|
| `Literal` | 必须提供 JSON `Value` |
| `Recipe` | `SourcePath` 必须是已声明的 Recipe 参数 |
| `Tag` | `SourcePath` 必须是已声明的 TagId |
| `Event` | `SourcePath` 为 EventId |
| `NodeOutput` | `SourceNodeId + SourcePath` 必须引用同一 Flow 的节点输出 |
| `Context` | `SourcePath` 为运行上下文变量 |
| `SecretRef` | 只能引用已声明的 SecretRef 名称，不能内嵌 Secret 值 |

Binding 的 `TargetPath` 必填，可带 `Required`、`DefaultValue` 和 `ValueSchema`。Action 的 `OutputBindings` 将输出路径映射到 Flow Context 变量。

类型不一致时必须显式声明 `Conversion=ToString/ToNumber/ToBoolean/Json`；单位不一致始终拒绝，不能通过转换静默改变物理含义。

## 4. Device Alias

```text
Flow Node → DeviceAlias → Station Alias Binding → DeviceInstance → DriverVersion
```

更换设备实例只修改 Bundle 的 `Aliases`，不修改 Flow 节点结构。测试已验证两个不同驱动通过同一 Flow 组合，以及 `METER_A` 换绑后 Flow JSON 不变。

## 5. Station Bundle

Bundle 包含：

- StationId、Version、DisplayName
- DriverPackageLock：DriverId、DriverVersion、ContractVersion、ManifestSha256
- DeviceInstance 定义和 SecretRef
- Device Alias 绑定
- Flow、Tag、Alarm、Recipe、View
- PackageRoot（必须是相对路径，不能 `..` 越界）

ManifestSha256 必须是 64 位十六进制。示例中的 `aaaa.../bbbb...` 是占位值，真实发布时必须根据实际 Manifest 计算，不能用示例哈希代替生产锁定。

`SecretReference` 只包含 Name、Provider、Reference；`ConnectionValues` 中被 `SecretParameters` 标记的字段会被校验器拒绝，避免明文 Secret 进入 Bundle。

## 6. 校验规则

聚合校验器拒绝：

- 不支持的 SchemaVersion
- 重复 Node/Instance/Alias/Tag/Alarm/Flow/Driver Lock ID
- 循环、不可达节点、未知后续节点和 DependsOn
- 未知 Alias、Recipe 参数、Tag、SecretRef
- 缺少 Action Alias/ActionId、Condition 分支、Data 输入输出、Wait 时长、Interlock ResourceKey
- SubFlow 自引用或引用不存在的 Bundle Flow
- 明文 Secret、非法驱动锁、越界 PackageRoot
- Alarm 缺少阈值或引用未知 Tag

校验失败不会生成可发布的 Station Bundle。

## 7. 文件

- [JSON Schema](schemas/station-bundle-v0.1.schema.json)
- [跨驱动示例 Bundle](examples/station-bundle-minimal.json)
- 实现：`src/Station.Flow.Contracts`
- 测试：`tests/Station.Flow.Contracts.Tests`

## 8. 当前边界

- 不在此 Task 执行 Flow，不生成 ExecutionPlan，不调用设备
- Driver Capability/Action 是否匹配将在 Flow Compiler 阶段结合 Driver Contract 校验
- 并行调度与补偿由 [Station Flow Advanced v0.1](Station-Flow-Advanced-v0.1.md) 定义；重试幂等、复杂条件求值和任意脚本不属于首版运行时承诺
- 视图只保存抽象 ViewDefinition，不包含 WPF 类型或设备专用面板
