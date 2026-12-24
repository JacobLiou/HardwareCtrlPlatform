# TASK-008：Driver Host 与本机 IPC

- 状态：Pending
- 阶段：Phase A
- 依赖：TASK-007
- 权威上下文：[目标架构](../docs/architecture/架构设计.md)、[ADR-002](../decisions/ADR-002-full-driver-migration.md)

## Intent

建立真实的外部驱动进程边界，使独立 Driver Package 可以通过统一 Remote Endpoint 被平台发现、调用和监控。

## Scope

- 通过 ADR 冻结首版本机 IPC 与版本化 JSON DTO
- 实现 Driver Host 启动/停止、Handshake、Invoke、Cancel、Event、Heartbeat
- 实现 Host 异常退出、结果不确定、事件背压和受控重启语义
- 支持独立 x86 Host，不将 COM/Native 约束扩散到主控制面

## Acceptance Criteria

- 平台核心与测试驱动无 ProjectReference 依赖
- Host 崩溃不导致主进程崩溃，在途请求结果可解释
- Heartbeat 丢失后停止新派发，恢复不假设物理状态已恢复
- 首版只实现一种 IPC，传输选择有 ADR 和互操作测试

## Verification Evidence

Not Run。
