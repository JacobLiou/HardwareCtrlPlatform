# ADR-005：首版 Flow 使用 DAG 与声明式 Binding

> 状态：Accepted
> 关联：[Station Flow Contracts v0.1](../docs/spec/Station-Flow-Contracts-v0.1.md)、[TASK-015](../tasks/TASK-015-flow-contracts.md)

## Context

工位需要跨驱动编排，但不能为每种设备新增 C# Workflow 子类。首版契约必须允许数据化表达，同时避免把任意脚本、隐式循环和设备类型直接带入平台核心。

## Decision

1. Flow 使用有向无环图，Start/End/Action/Data/Condition/Wait/Parallel/Interlock/SubFlow 为受限节点集合。
2. 节点通过 NextNodeId、True/FalseNextNodeId 和 DependsOn 表达控制边；DependsOn 是前驱依赖，不是当前节点出边。
3. 输入只允许 Literal、Recipe、Tag、Event、NodeOutput、Context、SecretRef。
4. 设备通过 DeviceAlias 绑定到 Station Instance；Alias 换绑不改变 Flow。
5. Station Bundle 锁定 DriverVersion、ContractVersion 和 ManifestSha256，禁止明文 Secret 和越界包路径。
6. 不在首版提供任意脚本、任意循环或设备专用节点。

## Consequences

- 校验器可以在发布前拒绝非法图、未知引用和 Secret 泄漏。
- 跨驱动 Flow 与物理设备解耦，后续 Compiler/Runtime 可以使用同一 Bundle。
- 复杂循环、脚本和动态节点需要后续 ADR 与运行时设计，不得通过扩展字段偷偷引入。
