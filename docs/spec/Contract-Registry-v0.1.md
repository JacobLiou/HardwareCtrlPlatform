# Contract Registry v0.1

> 状态：已实现
> 关联：[Plugin Contracts v0.1](Plugin-Contracts-v0.1.md)、[TASK-004](../../tasks/TASK-004-contract-registry.md)
> 实现项目：`Device.Plugin.Runtime`

## 1. 职责

Contract Registry 负责：

- 从 Manifest 加载 Capability Document
- 校验包身份、版本、描述语义和默认值
- 按 `(DriverId, DriverVersion, ContractVersion)` 注册不可变描述
- 查询 Action、Property 和 Event
- 为动态调试、Generic Invoker 和 Flow Compiler 提供同一能力来源

当前契约版本精确匹配 `0.1`。

## 2. 加载与路径安全

- Manifest 的 `capabilitiesFile` 必须是包目录内的相对路径
- 拒绝绝对路径以及通过 `..` 逃逸包目录的路径
- 文件、JSON 和反序列化错误转换为带路径定位的契约错误
- Manifest 与 Capability 的 DriverId、DriverVersion、ContractVersion 必须一致
- 任一校验失败时整包拒绝，不进行部分注册

## 3. 描述语义校验

校验会聚合错误，而不是只返回第一个问题：

- 必填身份、入口、Runtime、Architecture、DeviceModels
- 重复 ActionId、PropertyId、EventId 和 Connection 参数名
- Action 输入必须为 Object Schema
- Timeout/Poll 时间必须大于 0
- Object required 引用必须存在于 properties
- Array 必须声明 item Schema
- 数值边界、排他边界、字符串/数组长度和非法嵌套
- Connection DefaultValue 必须通过对应 ValueSchema

`ValueSchema.type`、`Action.sideEffect`、调用方和结果状态等值类型字段由 JSON 反序列化强制必填，避免缺失字段被误认为默认合法值。

## 4. ValueSchema 运行值规则

- Null 仅在 `nullable=true` 或 `type=null` 时允许
- Integer 不接受字符串或小数，Number 必须是有限数值
- Object 在显式声明 `properties` 时拒绝未知字段
- Object 的 required 属性缺失会逐项报告
- Array 逐项验证，并检查 MinItems/MaxItems
- EnumValues 使用 JSON 值比较
- Minimum/Maximum 支持排他边界

## 5. Registry 版本行为

- 同一 DriverId 可注册多个 DriverVersion
- 同一 `(DriverId, DriverVersion, ContractVersion)` 不得重复注册
- 不提供原地更新接口；能力变化必须发布新版本
- 查询未知 Driver/Action/Property/Event 时返回包含 ID 和版本的诊断错误

## 6. 当前边界

- 已实现描述加载、校验、版本注册和值校验
- Driver Package 的目录扫描、实例管理和 SecretRef 由 TASK-005 负责
- Generic Invoker、ResourceScheduler 和 Remote Endpoint 由后续任务负责
