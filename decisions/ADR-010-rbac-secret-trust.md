# ADR-010：本地可用生产、最小权限与显式信任边界

> 状态：Accepted
> 关联：[Security / Secret / Trust v0.1](../docs/spec/Security-Secret-Trust-v0.1.md)、[TASK-023](../tasks/TASK-023-security-and-signing.md)

## Context

生产工位需要保护高风险操作和凭据，同时不能因为默认安全配置让本地生产 Start 失效。包和 Bundle 也需要来源与完整性验证，不能信任包内自声明的信任信息。

## Decision

1. 默认本地身份为 Operator，允许 Production Start，高风险操作按 Engineer/Maintainer/Admin 分级。
2. 授权和 Secret 访问都写审计，拒绝与允许同样留痕，不记录 Secret 值。
3. Secret 使用 Environment 或 DPAPI，按 InstanceId 控制访问，Flow 只在运行时解析。
4. 驱动包和 Station Bundle 采用哈希、AllowList、RSA-SHA256 和预置受信公钥。
5. 默认 Disabled 只用于开发，生产必须显式配置信任策略。
6. 激活失败保留上一完整 Active，包扫描失败不产生部分注册。

## Consequences

- 本地生产可用性与高风险授权边界同时成立。
- Secret 不进入 Bundle、普通日志、Trace、Session 或导出。
- 包和 Bundle 的信任验证可测试、可审计，且不伪造企业身份或密钥服务。
