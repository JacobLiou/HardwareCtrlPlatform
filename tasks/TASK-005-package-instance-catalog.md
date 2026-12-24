# TASK-005：Driver Package 与 Device Instance 目录

- 状态：Completed
- 阶段：Phase A
- 依赖：TASK-004
- 权威上下文：[目标架构](../docs/architecture/架构设计.md)

## Intent

实现从磁盘驱动包到可配置设备实例的管理边界，使包版本、连接参数、ResourceKey 和运行状态可追踪。

## Scope

- 实现 Package Discovery、Manifest 校验和版本目录
- 实现 Device Instance Registry、Connection Schema 校验、SecretRef 与 ResourceKey
- 支持 Device Alias 到 Instance 的绑定及版本锁定
- 增加缺包、重复实例、非法连接和 Secret 泄露测试

## Acceptance Criteria

- 新增包目录无需修改平台核心即可被发现
- 非法包或实例配置 fail-fast 且错误聚合可定位
- SecretRef 不出现在日志、快照或序列化普通配置中
- Alias 重绑定不改变 Flow 定义

## Verification Evidence

2026-12-24 实际执行：

```text
[x] dotnet test tests/Device.Plugin.Runtime.Tests/Device.Plugin.Runtime.Tests.csproj --nologo
    PASS — 20 runtime tests，含包原子性、实例、Alias 与 Secret 脱敏
[x] pwsh -File scripts/Test-RepoLinks.ps1
    PASS — 189 local links in 70 Markdown files
[x] dotnet build HardwareCtrlTool.sln --nologo
    PASS — 0 warnings, 0 errors
[x] dotnet test HardwareCtrlTool.sln --no-build --nologo
    PASS — 238 passed, 0 failed, 0 skipped
[x] git diff --check / git diff --cached --check
    PASS
```

产物：`DriverPackageCatalog`、`DeviceInstanceRegistry`、`DriverPackageInfo`、`DeviceInstanceSnapshot` 与 `Package-And-Instance-Catalog-v0.1.md`。包扫描原子提交，实例精确锁定驱动版本，快照不包含 SecretRef 或 Secret 参数值。
