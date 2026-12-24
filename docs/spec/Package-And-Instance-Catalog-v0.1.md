# Driver Package 与 Device Instance Catalog v0.1

> 状态：已实现
> 关联：[Contract Registry v0.1](Contract-Registry-v0.1.md)、[TASK-005](../../tasks/TASK-005-package-instance-catalog.md)
> 实现项目：`Device.Plugin.Runtime`

## 1. Driver Package Catalog

Catalog 扫描指定根目录下的 `*.manifest.json`，通过 `DriverContractLoader` 加载并校验所有包。

每个 PackageInfo 包含：

- DriverContract
- PackageDirectory / ManifestPath
- DriverId / DriverVersion / ContractVersion
- Manifest 与 Capability 内容的 SHA-256 描述哈希

### 原子扫描

- 所有 Manifest 按路径排序处理
- 所有包加载、引用和重复版本检查成功后，才一次性替换当前 Catalog 和 Contract Registry
- 任一包失败时，当前已发布目录保持不变，不产生部分注册
- 同一 `(DriverId, DriverVersion, ContractVersion)` 出现在多个目录时拒绝，避免版本来源歧义

当前扫描是启动/受控加载边界，不是运行中热更新协议。扫描只排除包根目录相对路径中的 `bin/obj/.git/.vs`，避免源包与构建输出副本重复注册，同时允许包根本身位于构建输出目录。

## 2. Device Instance

DeviceInstanceDefinition 包含：

- InstanceId
- DriverId / DriverVersion（精确版本锁定）
- 非敏感 ConnectionValues
- SecretReferences
- 可选 ResourceKey；未提供时使用 InstanceId

注册时校验：

- 实例 ID 唯一，驱动包必须存在
- 连接参数名必须在 Connection Schema 中声明
- 必填参数必须有值、SecretRef 或 DefaultValue
- 普通值通过 ValueSchema 校验
- Secret 参数禁止明文值，必须使用非空 SecretRef
- 非 Secret 参数不能使用 SecretRef

## 3. 快照与敏感信息

公开 `DeviceInstanceSnapshot` 只包含：

- InstanceId、DriverId、DriverVersion
- Effective ResourceKey
- State
- 非敏感 ConnectionValues

Secret 参数值和 SecretReferences 不进入公开快照。后续日志、诊断和普通导出必须复用该脱敏边界，不能直接序列化完整 Definition。

## 4. Device Alias 绑定

- Alias 在 Registry 内唯一
- BindAlias 要求目标 Instance 已存在
- 允许将同一 Alias 重新绑定到另一个实例
- 一个实例可被多个 Alias 引用
- Unbind 后按 Alias 查询返回明确错误

Flow 只保存 Alias，不保存物理 InstanceId。重绑定只改变 AliasBinding，不改变 Flow 节点或 Action 描述。

## 5. 当前边界

- 已实现包发现、描述哈希、实例注册、Alias 和脱敏快照
- SecretRef 的实际解析器、凭据存储和授权由 TASK-023 负责
- ResourceScheduler、Generic Invoker 和 Remote Driver Host 由后续任务负责
