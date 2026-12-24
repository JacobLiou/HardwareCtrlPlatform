# TASK-014：Generic Tag Bridge 与 Alarm 复用

- 状态：Pending
- 阶段：Phase B
- 依赖：TASK-013
- 权威上下文：[目标架构](../docs/architecture/架构设计.md)、[Tag Spec](../docs/spec/Tag-Data-Plane.md)、[Alarm Spec](../docs/spec/Alarm-System.md)

## Intent

把描述式 Property/Event 统一映射到现有 Tag 质量和 Alarm 体系，使新驱动自动获得轮询、事件、报警和趋势能力。

## Scope

- 实现基于 Property Descriptor 的轮询、写入和 Event Subscription
- 复用 ITagStore、Good/Bad/Stale/Unknown 与 AlarmEngine
- 处理断线、非法输出、Schema 失败和事件队列溢出
- 切换新路径，避免旧 CapabilityTagAdapter 重复轮询

## Acceptance Criteria

- 新 Property/Event 不需要修改 C# Tag Adapter
- 现有 Threshold/Quality Alarm、互锁和历史无需设备专属修改即可工作
- 新旧路径不会对同一属性重复采集或写入
- Secret 不进入 Tag Message、Alarm 或日志

## Verification Evidence

Not Run。
