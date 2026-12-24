# ADR-002：现有驱动全量直迁且不设置 Legacy Driver Adapter

- 状态：Accepted
- 日期：2026-12-24
- 关联：[目标架构](../docs/architecture/架构设计.md)、[ADR-001](ADR-001-descriptive-device-capabilities.md)

## Context

现有 UDL、Native、Simulator 具有可复用的通信实现、设备行为和测试证据，但旧进程内 Runtime 与强类型调用结构不符合目标插件架构。曾讨论通过 Legacy Adapter 长期包裹旧设备栈。

## Decision

不设置 Legacy Driver Adapter。现有 UDL、Native、Simulator 全部直接迁移为独立 Driver Package，并直接实现新的描述与调用契约。

生产环境统一使用：

```text
Studio / Flow / Tag Bridge
→ Generic Invoker
→ Remote Driver Endpoint
→ Driver Host
→ Driver Package
```

迁移通信实现、设备知识和测试证据，不保留旧 `IDevice` 对象模型作为跨层契约。Simulator 与真实驱动使用相同的描述、Host、调用、调度和审计路径。

## Consequences

- 保留现有驱动投资，同时避免长期维护新旧两套设备主路径。
- UDL 的 x86 COM 约束隔离到独立 x86 Driver Host。
- 旧 Proxy、Resolver、`IUdlServerClient`、In-Process Runtime 和旧 Tag Adapter 在迁移验证后退役。
- 迁移必须逐驱动提供行为等价证据，不能以未完成适配为由保留隐藏回退。
- 真实设备有副作用操作禁止为了新旧对比而双发。

## Verification

- 所有 Simulator 均通过 Remote Driver Endpoint 运行，无进程内特殊路径。
- Native/UDL 包内直接处理通用 Invoke Request，不构造旧 DeviceCommand。
- 全部活跃工位切换后，架构检查不存在 Legacy Driver Adapter、旧调用回退或新旧双写路径。
