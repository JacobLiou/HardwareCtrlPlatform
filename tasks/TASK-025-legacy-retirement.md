# TASK-025：旧设备运行栈彻底退役

- 状态：Pending
- 阶段：Phase D
- 依赖：TASK-024
- 权威上下文：[ADR-002](../decisions/ADR-002-full-driver-migration.md)、[目标架构](../docs/architecture/架构设计.md)

## Intent

在所有活跃工位完成新架构切换后，删除旧设备调用结构和固定面板，形成单一、可维护的生产路径。

## Scope

- 对照迁移清单确认所有 UDL/Native/Simulator 和活跃工位已切换
- 删除旧 Proxy、Resolver、IUdlServerClient、In-Process Runtime、旧 Tag Adapter 和固定 DeviceType 面板
- 将仍有价值的行为用例迁移到 Conformance/Flow Tests
- 更新解决方案、文档、发布包和架构守卫

## Acceptance Criteria

- 不存在 Legacy Driver Adapter、旧调用回退或新旧双写路径
- 主 App 不再携带旧 UDL/COM 主进程依赖
- 全部活跃工位具有新路径验证证据；缺失时保持 Blocked 而不是强行删除
- 退役后构建、测试、Simulator、调试和 Golden Flow 全部通过

## Verification Evidence

Not Run。
