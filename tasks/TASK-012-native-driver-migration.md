# TASK-012：Native Driver 全量直迁

- 状态：Pending
- 阶段：Phase B
- 依赖：TASK-011
- 权威上下文：[ADR-002](../decisions/ADR-002-full-driver-migration.md)、[当前 Native 指南](../docs/design/Adding-Native-Driver.md)

## Intent

将 Native Sample 的设备通信与行为直接迁移为独立 Native Driver Package，验证非 Simulator 驱动也遵循相同插件边界。

## Scope

- 盘点并描述 Native Sample 已确认能力，不虚构真实硬件协议
- 迁移设备实现和参数校验，直接处理通用 Invoke Request
- 删除新路径对旧 Proxy、Resolver、DeviceCommand 的依赖
- 建立 Native Conformance 与必要的真机/非真机证据分类

## Acceptance Criteria

- Native Package 可独立安装、发现、调试和参与 Conformance
- 不经过旧 `IUdlServerClient` 或 In-Process Runtime
- 若样例不代表真实硬件，文档明确证据边界，不声称真机通过
- 平台核心不包含 Native 型号特殊分支

## Verification Evidence

Not Run。
