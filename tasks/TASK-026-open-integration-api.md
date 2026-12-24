# TASK-026：受控开放 API 与第三方集成

- 状态：Pending
- 阶段：Phase E
- 依赖：TASK-025
- 权威上下文：[PM 产品规划](../docs/prd/PM产品规划.md)

## Intent

在单机新架构稳定后，向授权第三方提供设备、Tag、Flow、Alarm、Session 和版本的受控集成能力。

## Scope

- 定义版本化只读查询、Tag 订阅和受控运行 API
- 复用 RBAC、RequestId、Audit、超时和资源调度
- 提供客户端契约、兼容性测试和集成示例
- 不发明 MES 字段，真实外部系统契约单独确认

## Acceptance Criteria

- 未认证/未授权调用不能读取敏感信息或控制设备
- API 不绕过 Generic Invoker、Flow Runtime 和资源互锁
- 版本兼容、断连、背压和错误语义有自动化测试
- 外部真实系统契约未确认前只提供平台自有通用 DTO

## Verification Evidence

Not Run。
