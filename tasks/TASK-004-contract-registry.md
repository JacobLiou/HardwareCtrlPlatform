# TASK-004：Contract 校验与 Registry

- 状态：Completed
- 阶段：Phase A
- 依赖：TASK-003
- 权威上下文：[目标架构](../docs/architecture/架构设计.md)、[ADR-001](../decisions/ADR-001-descriptive-device-capabilities.md)

## Intent

让平台能够加载、严格校验、版本化保存和查询不可变驱动描述，为动态调试和 Flow 编译提供同一能力目录。

## Scope

- 实现 Descriptor Loader、Schema/引用校验、Contract Registry
- 支持按 DriverId、Version、ContractVersion 查询 Action/Property/Event
- 实现参数与返回值的基础 JSON 类型、必填、枚举、数值范围校验
- 增加重复 ID、非法引用、版本冲突和未知必填语义测试

## Acceptance Criteria

- 非法描述整包拒绝，不产生部分注册
- 同版本描述不可原地修改，多版本可并存
- Registry 不引用具体驱动或旧设备运行栈
- 两种不同结构驱动可被发现和查询

## Verification Evidence

2026-12-24 实际执行：

```text
[x] dotnet test tests/Device.Plugin.Runtime.Tests/Device.Plugin.Runtime.Tests.csproj --nologo
    PASS — 11 registry/value-validation tests（首次 3 个断言写法失败后修正并重跑通过）
[x] pwsh -File scripts/Test-RepoLinks.ps1
    PASS — 186 local links in 69 Markdown files
[x] dotnet build HardwareCtrlTool.sln --nologo
    PASS — 0 warnings, 0 errors
[x] dotnet test HardwareCtrlTool.sln --no-build --nologo
    PASS — 229 passed, 0 failed, 0 skipped
[x] git diff --check / git diff --cached --check
    PASS
```

产物：`Device.Plugin.Runtime`、`ContractRegistry`、`DriverContractLoader`、`DriverContractValidator`、`ValueSchemaValidator` 与 `Contract-Registry-v0.1.md`。支持多版本、聚合校验、严格未知字段拒绝、默认值校验和包路径逃逸防护。
