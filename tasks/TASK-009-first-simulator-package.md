# TASK-009：第一个 Simulator 全链路迁移

- 状态：In Progress
- 阶段：Phase B
- 依赖：TASK-008
- 权威上下文：[ADR-002](../decisions/ADR-002-full-driver-migration.md)、[目标架构](../docs/architecture/架构设计.md)

## Intent

将现有 Power Meter Simulator 的模拟行为直接迁移为独立 Driver Package，打通安装、发现、连接、调用、事件、审计的端到端闭环。

## Scope

- 编写现有已确认能力的 Descriptor 和 Manifest
- 迁移模拟状态、读功率、波长设置、健康和故障行为
- 直接处理通用 Invoke Request，不构造旧 DeviceCommand
- 建立旧 Simulator 基线与新包 Conformance 的等价测试

## Acceptance Criteria

- 新包无平台内部程序集依赖并运行在 Driver Host
- 所有调用经过 Remote Endpoint，没有进程内 Simulator 特殊通道
- 已确认旧行为在新包中具有等价自动化证据
- 平台核心不包含 Power Meter 专属注册或 UI 分支

## Verification Evidence

Not Run。
