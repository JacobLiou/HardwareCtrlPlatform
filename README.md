# HardwareCtrlPlatform

用于工位 HMI / 工作站控制软件的 .NET 8 平台仓库。当前包含可运行的工位控制底座，并正在向**插件化、描述契约驱动、可积木式编排的通用硬件控制平台**演进。

> 当前代码与目标架构分阶段并存。阅读时请先区分“当前已经实现的行为”和“规划中的目标能力”。

## 快速开始

```powershell
dotnet build HardwareCtrlTool.sln
dotnet test HardwareCtrlTool.sln
dotnet run --project src/Station.App/Station.App.csproj -p:PlatformTarget=x86
```

仓库链接与文档结构验证：

```powershell
pwsh -File scripts/Test-RepoLinks.ps1
```

## 从这里开始

| 目的 | 入口 |
|---|---|
| Agent 工作规则与上下文路由 | [AGENTS.md](AGENTS.md) |
| 工程知识总导航 | [docs/README.md](docs/README.md) |
| 当前项目、模块和关键类型 | [当前实现总览](docs/context/overview.md) |
| 产品愿景、目标用户与产品边界 | [PM 产品规划](docs/prd/PM产品规划.md) |
| 插件、驱动迁移、Generic Invoker、Flow 目标架构 | [架构设计](docs/architecture/架构设计.md) |
| 当前行为契约：Device / Tag / Workflow / Alarm / Session | [docs/spec](docs/spec/) |
| 当前实现与工程化指南 | [docs/design](docs/design/) |
| 已接受的架构与仓库决策 | [decisions](decisions/) |
| 工程变更意图与验收证据 | [tasks](tasks/) |
| 验证策略 | [docs/verification/strategy.md](docs/verification/strategy.md) |
| Agent 上下文路由评测 | [evals/context-routing.md](evals/context-routing.md) |

## 当前实现

- `Device.Contracts`：当前强类型 Capability、Common Result/Health、Tag 契约
- `Device.Server / Device.Client`：当前进程内 Runtime、调度、审计与 Proxy
- `Device.Drivers.Udl / Drivers.Samples / Simulators`：当前 UDL、Native 与模拟实现
- `Device.Hosting / Device.Tags`：当前配置装配、设备生命周期与 Tag 数据面
- `Station.Workflow`：显式状态、互锁、超时、取消、Fault/Reset、Trace
- `Station.Alarms / Session / Observability`：报警、local-first 追溯、上传与文件日志
- `Station.App / Station.Shell`：WPF-UI FluentWindow/NavigationView/Card、统一设计系统、通用控件，以及可见的 `Plugin Debug` 动态驱动调试工作区
- `Station.Flow.Contracts`：首版 DAG、Binding、Device Alias、Station Bundle 与发布校验器
- `Station.Flow`：真实 Driver Contract 驱动的 Compiler、不可变 ExecutionPlan、顺序/并行 Runtime、RunContext、NodeTrace、Workflow 复用、Golden Flow MVP 与 SubFlow/补偿
- `Station.Bundle`：不可变版本库、兼容性报告、原子激活/回滚与启动时 Plan 边界
- `Station.App Production`：Structured/Canvas Studio、生产 HMI、生产 DriverHostManager 与运行中版本冻结
- `Station.Semantics`：首批真实契约 Semantic Profile、设备替换影响分析与发布前兼容性校验
- `Station.Security`：RBAC、SecretRef/DPAPI、访问审计、包/Bundle 哈希与签名信任策略

当前实现指南见 [docs/design](docs/design/)，当前行为契约见 [docs/spec](docs/spec/)。

## 目标架构

```text
Independent Driver Packages
        ↓
Driver Host + Generic Invoker + Contract Registry
        ↓
Data-driven Flow + Station Bundle
        ↓
Station Studio / Runtime / HMI
```

已确定的目标决策：

- 设备能力通过松散、可版本化的描述契约暴露，不以设备专属代码接口作为平台接入前提
- 现有 UDL、Native、Simulator 全部直接迁移为独立 Driver Package，不设置 Legacy Driver Adapter
- 单驱动调试与跨驱动 Flow 共用 Generic Invoker、Resource Scheduler、Audit 和 Trace
- Workflow、Alarm、Session、Upload、Observability 等公共服务优先复用
- 新工位最终通过 Station Bundle 交付，而不是继续复制 App 修改设备专属代码

详见 [目标架构设计](docs/architecture/架构设计.md) 和 [ADR-002](decisions/ADR-002-full-driver-migration.md)。

## 仓库组织

```text
AGENTS.md / README.md       Agent 工作合同 / 项目导航
docs/
  context/                  当前项目与系统背景
  intention/                WHY 与历史演进
  prd/                      产品目标与需求
  spec/                     当前行为的精确契约
  architecture/             目标系统边界
  design/                   当前实现与工程设计
  verification/             验证策略与证据要求
decisions/                  ADR：长期决策记忆
tasks/                      工程变更意图与验收
knowledge/                  辅助知识与历史参考，非最高权威
.agent/                     本地临时 Agent 上下文，Git 忽略
.devin/skills/              可复用 Devin Agent 工作流
evals/                      Agent 上下文与系统质量评测
src/ / tests/               实现与可执行验证
scripts/                    工程与仓库验证脚本
```

外部 Jira、Wiki、SharePoint、M365 等动态信息继续由外部 System of Record 维护，不在本仓库复制。
