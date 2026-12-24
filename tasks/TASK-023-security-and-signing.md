# TASK-023：RBAC、Secret、包与配置签名

- 状态：Pending
- 阶段：Phase D
- 依赖：TASK-022
- 权威上下文：[目标架构](../docs/architecture/架构设计.md)

## Intent

建立生产环境所需的操作者身份、最小权限、凭据保护以及驱动包和 Station Bundle 的来源与完整性验证。

## Scope

- 实现 Operator/Engineer/Maintainer/Admin 角色和高风险操作授权
- 将 Actor 写入 Action、Debug、Alarm、Flow、发布和配置 Audit
- 实现 SecretRef 解析、脱敏和按实例访问边界
- 实现包哈希、签名/信任策略和发布审计

## Acceptance Criteria

- 未授权写操作、Shelve、驱动安装和发布被拒绝且有审计
- Secret 不出现在 Bundle、日志、Trace、Session 或普通导出中
- 被篡改或无有效信任的包按策略拒绝，不产生部分注册
- 权限变更不破坏本地生产运行的可用性与故障安全边界

## Verification Evidence

Not Run。
