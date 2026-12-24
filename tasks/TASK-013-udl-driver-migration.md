# TASK-013：UDL x86 Driver Package 全量直迁

- 状态：Pending
- 阶段：Phase B
- 依赖：TASK-012
- 权威上下文：[ADR-002](../decisions/ADR-002-full-driver-migration.md)、[当前 UDL 平台](../docs/design/UDL-Device-Platform-README.md)

## Intent

将现有 UDL COM 设备实现迁移到独立 x86 Driver Host，在保留已确认通信行为的同时隔离 COM 位数、生命周期和异常。

## Scope

- 迁移 UDL Engine Session、Power Meter、Laser、Optical Switch 的已确认实现
- 提供 Descriptor、x86 Package、健康、重连和新结果语义
- 直接处理通用 Invoke Request，不构造旧 DeviceCommand
- 完成 Host 崩溃、COM 生命周期和真机验收记录

## Acceptance Criteria

- 主 App 不再直接承载 UDL COM，UDL Host 异常不导致主进程崩溃
- 已确认旧能力在新包中均有 Conformance 或明确真机验证
- 不出现旧 Proxy/Resolver 回退或新旧双写
- 真机不可用时必须标记 Blocked，并仅报告已完成的自动化证据

## Verification Evidence

Not Run。
