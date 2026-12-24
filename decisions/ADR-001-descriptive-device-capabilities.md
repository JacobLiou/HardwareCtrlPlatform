# ADR-001：使用描述式设备能力契约

- 状态：Accepted
- 日期：2026-12-24
- 关联：[PM 产品规划](../docs/prd/PM产品规划.md)、[目标架构](../docs/architecture/架构设计.md)

## Context

当前平台通过强类型 Capability、Proxy、Resolver 和固定 DeviceType 面板识别设备。每增加一种硬件能力，都可能需要修改多个平台项目，无法形成独立驱动生态。

## Decision

新架构以机器可读、可版本化的描述契约作为设备能力的唯一平台接入前提。平台通过 Action、Property、Event、Connection Schema 和通用 Invocation DTO 发现并调用能力。

平台内部可以存在 Generic Invoker、Driver Endpoint 等通用服务接口，但不得要求新设备实现 `IXxxDevice` 等设备专属接口。驱动内部实现方式不受此限制。

## Consequences

- 新驱动应不修改、不重新编译平台核心。
- 调试台和 Flow 由描述与 Schema 驱动，不再依赖固定设备面板和分发分支。
- 私有 Action 支持“可发现、可调试、可编排”；跨厂商替换还需要 Semantic Profile，不能混为一谈。
- 当前强类型接口仅代表现有实现，不是目标插件契约。

## Verification

- 两个能力结构不同的驱动包无需修改平台核心即可注册和调用。
- 新驱动接入不新增设备专属 ProjectReference、Proxy 或 UI 面板。
