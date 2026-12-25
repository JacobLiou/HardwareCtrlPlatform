# ADR-009：Semantic Profile 只从真实契约派生

> 状态：Accepted
> 关联：[Semantic Profiles v0.1](../docs/spec/Semantic-Profiles-v0.1.md)、[TASK-022](../tasks/TASK-022-semantic-profiles.md)

## Context

设备替换需要标准语义，但如果凭空设计全行业 Profile，会虚构设备能力并掩盖真实驱动差异。

## Decision

1. 首批 Profile 只从已确认的 Power Meter 和 Laser Source 契约派生，不声明行业覆盖。
2. 兼容性同时检查 Action/Property/Event、Schema、单位、RetrySafety、访问权限和错误映射。
3. 替换只修改 Device Alias，保留 Flow 结构哈希；不兼容时不生成 UpdatedBundle。
4. 私有扩展明确标记为非标准能力，不能冒充标准替换能力。
5. 缺少 Profile 只产生告警；明确的不兼容阻止发布。
6. 没有真实跨厂商硬件时，只能记录模拟/示例驱动证据边界，不宣称真机替换成功。

## Consequences

- 同能力驱动可以通过 Alias 替换而不修改 Flow。
- 设备差异在发布前可见，而不是在生产运行时才暴露。
- 每个新 Profile 都需要真实契约和替换证据才能扩大覆盖范围。
