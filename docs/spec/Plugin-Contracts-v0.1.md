# Driver Plugin Contracts v0.1

> 状态：v0.1 frozen
> 关联：[ADR-001](../../decisions/ADR-001-descriptive-device-capabilities.md)、[TASK-003](../../tasks/TASK-003-plugin-contracts-v0-1.md)
> 适用范围：独立 Driver Package、Generic Invoker、Driver Host、动态调试与数据化 Flow。本文描述目标契约，不表示 Registry/Host 已全部实现。

## 1. 契约文件

| 契约 | JSON Schema | 作用 |
|---|---|---|
| Package Manifest | [driver-manifest-v0.1.schema.json](schemas/driver-manifest-v0.1.schema.json) | 驱动身份、版本、运行环境、入口和能力文件位置 |
| Capability Document | [driver-capabilities-v0.1.schema.json](schemas/driver-capabilities-v0.1.schema.json) | Connection、Action、Property、Event 和 ValueSchema |
| Generic Invocation | [driver-invocation-v0.1.schema.json](schemas/driver-invocation-v0.1.schema.json) | Invoke、Cancel、Result 和 Event Envelope |

所有线格式字段使用 camelCase，枚举使用 camelCase 字符串。当前支持的 `contractVersion` 仅为 `0.1`。

## 2. Package Manifest

Manifest 至少包含：

- `contractVersion`
- `driverId` / `driverVersion`
- `displayName`
- `runtime` / `architecture` / `entryPoint`
- `deviceModels`
- `capabilitiesFile`

示例：[simulator-driver.manifest.json](examples/simulator-driver.manifest.json)。示例是契约说明，不是可直接安装的正式驱动包。

同一 DriverVersion 发布后，其能力文档不得原地改变。Manifest 与 Capability Document 的 DriverId、DriverVersion、ContractVersion 必须一致，由 Contract Registry 在 TASK-004 校验。

## 3. Connection 与 ValueSchema

Connection 只描述创建实例需要的参数，不指定厂商通信协议。每个参数具有：

- `name` / `displayName`
- `schema`
- `required` / `secret`
- 可选 `defaultValue` / `description` / `ui`

`secret=true` 的字段不得进入普通日志、Audit、Session 或非脱敏导出。

ValueSchema 支持：

- `null / boolean / integer / number / string / object / array`
- Object `properties` 与 `required`
- Array `items`
- `enumValues`
- `minimum / maximum` 与 `exclusiveMinimum / exclusiveMaximum`
- 字符串长度、数组长度、单位和 `nullable`

`exclusiveMinimum=true` 时排除 minimum 本身。例如 Simulator wavelength 使用 `minimum=0 + exclusiveMinimum=true`，对应现有 `> 0` 行为。

`ui` 只允许分组、编辑器建议、格式和顺序，不允许注入 XAML、脚本或任意 UI 代码。

## 4. Action / Property / Event

### Action

Action 至少具有稳定 `id`、`displayName`、`input`、`output` 和显式 `sideEffect`，并可声明：

- `sideEffect`：`readOnly | stateChange | physicalMotion`
- `retrySafety`：`notAllowed | beforeDispatchOnly | allowed`
- `supportsCancellation`
- `suggestedTimeoutMs`
- `description` 和受限 `ui`

`retrySafety` 只描述驱动动作的重试安全性。结果不确定时，即使声明 `allowed`，平台也不得默认透明重发；必须先确认未派发或通过状态查询/补偿明确处理。

### Property

Property 使用 `value` ValueSchema，并声明：

- `access`：`read | write | readWrite`
- `subscribable`
- 可选 `recommendedPollMs`
- 可选 `read` / `write` PropertyActionBinding

PropertyActionBinding 包含 `actionId`、可选 `fixedArguments` 和 `valuePath`。Read Binding 从 Action 输出按 ValuePath 提取值；Write Binding 将属性值合并到 Action 输入。固定参数和 ValuePath 都会在 Contract Registry 中校验。

### Event

Event 使用稳定 `id`、`displayName` 和 `payload` ValueSchema。Event Envelope 另外携带 DeviceInstanceId、OccurredAtUtc 和可选 Sequence。

## 5. Generic Invocation

Invoke Request 包含：

- `requestId / deviceInstanceId / actionId`
- `arguments`
- `context`
- 可选 `deadlineUtc`

Context 包含 Caller，并可携带 ResourceKey、RunId、NodeId、Actor 和 DeviceAlias。敏感连接值不属于公共 Context。

Invocation Result 同时包含两个维度：

| 字段 | 含义 |
|---|---|
| `status` | `succeeded / failed / cancelled / timedOut / indeterminate` |
| `completion` | `certain / unknown`，表示设备侧完成状态是否确定 |

关键语义：

- `succeeded` 必须是确定完成
- `failed` 表示明确失败
- `cancelled` 只用于驱动已确认取消
- `timedOut` 只表示平台停止等待，不证明物理动作停止，默认 `completion=unknown`
- 请求已派发后断线或 Host 异常应使用 `indeterminate + unknown`
- 平台错误与 DriverDiagnostic 分开，保留诊断但不把厂商错误码扩散成平台公共枚举

## 6. 已确认能力示例

以下 ActionId 是平台描述示例，不是新增厂商设备命令；它们只映射当前代码已经确认的 Simulator 行为：

- [Simulated Power Meter](examples/simulated-power-meter.capabilities.json)
- [Simulated Optical Switch](examples/simulated-optical-switch.capabilities.json)

两个示例具有不同 Action 数量、输入结构和 Property 订阅特征，用于证明契约不依赖设备专属代码接口。

## 7. 版本与边界

- v0.1 只支持当前契约版本精确匹配；后续兼容策略由新的 ADR/Spec 冻结。
- 当前强类型 `IOpticalPowerMeter` 等不属于此外部契约。
- 不在本契约中定义 UDL ProgID、Native Handle、MES 字段或未确认设备命令。
- 描述可解析不等于已注册成功；语义唯一性、跨引用、版本一致性和运行时参数校验由 Contract Registry 负责。
