# TASK-027：多工位监控、分发与回滚

- 状态：Pending
- 阶段：Phase E
- 依赖：TASK-026
- 权威上下文：[PM 产品规划](../docs/prd/PM产品规划.md)

## Intent

把单机 Station Runtime 扩展为多工位可观察、可受控分发和可回滚的运营体系，同时保持工位离线自治。

## Scope

- 实现工位注册、健康、版本和运行状态聚合
- 实现 Driver/Flow/Recipe/Station Bundle 的分发、校验、激活与回滚
- 实现离线缓存、断连状态、恢复同步和冲突处理
- 建立至少两个工位实例的端到端运营验收

## Acceptance Criteria

- 中心不可用时工位继续本地运行和保存，恢复后可对账
- 分发不绕过目标工位兼容校验和受控停止边界
- 多工位状态可区分实时、离线、未知和版本冲突
- 未实际运行多工位验收时不宣称 Fleet 完成

## Verification Evidence

Not Run。
