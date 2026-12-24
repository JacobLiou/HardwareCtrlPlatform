# TASK-020：Station Bundle 版本发布与回滚

- 状态：Pending
- 阶段：Phase D
- 依赖：TASK-019
- 权威上下文：[目标架构](../docs/architecture/架构设计.md)

## Intent

把设备实例、Alias、驱动锁、Flow、Recipe、Alarm、Tag 和视图组合为可校验、可发布、可激活、可回滚的工位版本。

## Scope

- 实现 Draft/Release/Active 模型、版本锁定和兼容性报告
- 实现发布前完整校验、Simulator 验证、原子激活和失败回滚
- 保证运行中的 Run 继续使用启动时版本
- 保持首版受控停止边界，不实现任意热更新

## Acceptance Criteria

- Release 不可变且包含所有相关版本与哈希
- 不完整或不兼容 Bundle 无法激活
- 激活失败可恢复上一完整版本，不产生半套配置
- 活跃 Run 不受后续 Draft/Release 影响

## Verification Evidence

Not Run。
