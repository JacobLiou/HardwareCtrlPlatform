# TASK-016：Flow Validator、Compiler 与 ExecutionPlan

- 状态：Completed
- 阶段：Phase C
- 依赖：TASK-015
- 权威上下文：[目标架构](../docs/architecture/架构设计.md)、[ADR-001](../decisions/ADR-001-descriptive-device-capabilities.md)

## Intent

在运行前把 Flow Definition 编译为不可变 ExecutionPlan，拦截引用、Schema、图、资源、重试和权限错误。

## Scope

- 实现描述解析、Alias 绑定、节点引用和输入输出 Schema 校验
- 实现非法环、不可达节点、无效汇合、资源竞争和副作用重试检查
- 生成包含版本锁定、绑定冻结和校验报告的不可变 ExecutionPlan
- 建立正反向编译测试和确定性哈希

## Acceptance Criteria

- 校验失败不能生成可执行计划
- 同一输入和版本产生确定性 ExecutionPlan/Hash
- 编辑 Draft 不改变已经生成的 Plan
- 所有编译错误带 NodeId、Binding 或 Alias 定位信息

## Verification Evidence

2026-12-24 实际执行：

```text
[x] dotnet test tests/Station.Flow.Tests/Station.Flow.Tests.csproj --nologo
    PASS — 14 tests：真实 Driver Action/Schema、单位、显式转换、输出绑定、资源冲突、稳定 PlanHash、多 Flow、Secret 隔离与依赖守卫
[x] pwsh -File scripts/Test-RepoLinks.ps1
    PASS — 254 local links in 87 Markdown files
[x] dotnet build HardwareCtrlTool.sln --nologo
    PASS — 0 warnings, 0 errors
[x] dotnet test HardwareCtrlTool.sln --no-build --nologo
    PASS — 343 passed, 0 failed, 0 skipped
[x] git diff --check / git diff --cached --check
    PASS
```

产物：`Station.Flow`、`FlowCompiler`、`FlowSchemaValidator`、不可变 `ExecutionPlan` 和 `Station-Flow-Compiler-v0.1.md`。Compiler 只发布计划，不执行 Flow；Runtime、RunContext 和 NodeTrace 留给后续 Task。
