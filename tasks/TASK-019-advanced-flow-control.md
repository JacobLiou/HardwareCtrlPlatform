# TASK-019：并行、汇合、子流程与安全补偿

- 状态：Completed
- 阶段：Phase C
- 依赖：TASK-018
- 权威上下文：[PM 产品规划](../docs/prd/PM产品规划.md)、[目标架构](../docs/architecture/架构设计.md)

## Intent

在基础顺序 Flow 之上增加工业工位需要的并行、汇合、子流程和显式失败补偿，同时保持资源与副作用安全。

## Scope

- 实现 Fork/Join、子流程和显式失败分支
- 实现有界等待、取消传播、并行节点轨迹与汇合错误语义
- 实现显式补偿节点和结果不确定时的人工/状态核对路径
- 扩展编译器检查资源竞争、不可达补偿和无效并行图

## Acceptance Criteria

- 不同 ResourceKey 可真实并行，同 Key 不会并发执行
- Abort/异常可传播到全部分支，Join 结果可解释
- 补偿不自动假设原动作成功，不盲目重复物理动作
- 子流程版本、输入输出和 Session 轨迹可关联

## Verification Evidence

2026-12-25 实际执行：

```text
[x] dotnet test tests/Station.Flow.Tests/Station.Flow.Tests.csproj --nologo
    PASS — 34 tests：真实并行、同 Key 串行、SubFlow、补偿、Abort、顺序回归和 Golden MVP
[x] pwsh -File scripts/Test-RepoLinks.ps1
    PASS — 276 local links in 91 Markdown files
[x] dotnet build HardwareCtrlTool.sln --nologo
    PASS — 0 warnings, 0 errors
[x] dotnet test HardwareCtrlTool.sln --no-build --nologo
    PASS — 363 passed, 0 failed, 0 skipped
[x] git diff --check / git diff --cached --check
    PASS
```

产物：BranchNodeIds、ResourceLockDeclared、SubFlow Resolver、ParentNodeId、FlowCompensation、Session 父子关联和 `Station-Flow-Advanced-v0.1.md`、ADR-006。不同 ResourceKey 已验证真实并行，同 Key 最大并发为 1；Unknown 默认 SkippedUnknown，不重复补偿。
