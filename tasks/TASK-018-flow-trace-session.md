# TASK-018：Flow Trace、Session、Alarm 与跨驱动 MVP

- 状态：Completed
- 阶段：Phase C
- 依赖：TASK-017
- 权威上下文：[Session Spec](../docs/spec/Workflow-Trace-And-Session.md)、[ADR-002](../decisions/ADR-002-full-driver-migration.md)

## Intent

完成两个独立驱动组成的首个可运行工位闭环，并让每次运行自动获得详细轨迹、报警、Session、上传和历史能力。

## Scope

- 扩展 FlowNodeTrace，记录 NodeId、ActionId、DriverVersion、RequestId 和结果确定性
- 复用 SessionRecorder/Store/Upload/History，增加 Flow、Recipe、驱动版本上下文
- 接入 Generic Tag、Alarm 和现有互锁
- 建立两个独立新驱动包组成的 Golden Flow 与 Simulator 验收

## Acceptance Criteria

- 同一 Run 只生成一份完整 Session，无重复 Recorder 订阅
- 可追踪节点输入输出白名单、耗时、重试、错误和版本
- Golden Flow 可重复验证 Completed/Aborted/Faulted 与 Reset
- 本地保存和补传保持现有可靠性，未执行上传时不虚假声明成功

## Verification Evidence

2026-12-25 实际执行：

```text
[x] dotnet test tests/Station.Flow.Tests/Station.Flow.Tests.csproj --filter "FullyQualifiedName~FlowGoldenMvpTests" --nologo
    PASS — 3 tests：Completed、Aborted、Faulted/Reset、Alarm 拒绝 Start、Shelve 后重跑、Session 去重、补传与历史
[x] pwsh -File scripts/Test-RepoLinks.ps1
    PASS — 264 local links in 89 Markdown files
[x] dotnet build HardwareCtrlTool.sln --nologo
    PASS — 0 warnings, 0 errors
[x] dotnet test HardwareCtrlTool.sln --no-build --nologo
    PASS — 357 passed, 0 failed, 0 skipped
[x] git diff --check / git diff --cached --check
    PASS
```

产物：`FlowSessionRecordFactory`、Session Step/Context Provider、Flow 上下文字段和 `Station-Flow-Mvp-v0.1.md`。真实 Power Meter + Laser Source 已完成 Golden Flow；每个 Run 一份 Session，FileUploadGateway 补传成功，未声称 MES 已接通。
