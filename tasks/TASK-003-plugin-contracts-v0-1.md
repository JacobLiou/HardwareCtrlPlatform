# TASK-003：插件描述与调用契约 v0.1

- 状态：Completed
- 阶段：Phase A
- 依赖：TASK-002
- 权威上下文：[ADR-001](../decisions/ADR-001-descriptive-device-capabilities.md)、[PM 产品规划](../docs/prd/PM产品规划.md)

## Intent

冻结不依赖设备专属代码接口的 Package、Connection、Capability、Invocation 和通用值模型，为后续 Registry、Host、调试与 Flow 提供稳定契约。

## Scope

- 新建无旧设备栈依赖的 `Device.Plugin.Contracts`
- 定义 Manifest、Action/Property/Event、参数 Schema、Invoke Request/Result、错误与完成确定性
- 提供 JSON Schema/示例描述与契约文档
- 增加序列化、默认值、非法枚举和结果不确定语义测试

## Acceptance Criteria

- 契约项目只依赖 BCL，不引用旧 Client/Server/Drivers
- 两种结构不同的描述样例无需修改契约程序集即可表达
- 外部契约不暴露 `IDevice`、ProgID、Native Handle 或虚构设备命令
- 全部契约测试和解决方案回归通过

## Verification Evidence

2026-12-24 实际执行：

```text
[x] dotnet test tests/Device.Plugin.Contracts.Tests/Device.Plugin.Contracts.Tests.csproj --nologo
    PASS — 10 contract/serialization/schema tests
[x] dotnet test tests/Platform.Architecture.Tests/Platform.Architecture.Tests.csproj --nologo
    PASS — 6 architecture guards，新 Contracts 项目保持 BCL-only
[x] pwsh -File scripts/Test-RepoLinks.ps1
    PASS — 183 local links in 68 Markdown files
[x] dotnet build HardwareCtrlTool.sln --nologo
    PASS — 0 warnings, 0 errors
[x] dotnet test HardwareCtrlTool.sln --no-build --nologo
    PASS — 217 passed, 0 failed, 0 skipped
[x] git diff --check / git diff --cached --check
    PASS
```

产物：`Device.Plugin.Contracts`、3 份 JSON Schema、2 份结构不同的 Capability 示例、`Plugin-Contracts-v0.1.md`。`sideEffect` 为显式必填，超时/断线可表达 `completion=unknown`。
