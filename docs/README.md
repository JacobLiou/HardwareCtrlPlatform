# Engineering Knowledge Index

本目录保存应随 Git Commit 一起恢复的工程真相。目标不是堆积文档，而是形成：

```text
Intention → PRD → Specification → Architecture → Design → Task → Code → Verification
```

## 权威边界

- **目标态**以 [PRD](prd/)、[Architecture](architecture/) 和 [ADR](../decisions/) 为主。
- **当前行为**以 [Specification](spec/)、当前代码和 [tests](../tests/) 为主。
- `intention/继续TODO.md` 与 `knowledge/references/` 中的历史材料不是当前契约。
- 发现文档与代码或决策冲突时，应明确报告，不得静默选择一份覆盖另一份。

## 目录导航

| 目录 | 内容 | 当前文档 |
|---|---|---|
| [context](context/) | 当前项目、模块、技术栈和关键类型 | [当前实现总览](context/overview.md) |
| [intention](intention/) | WHY、演进背景和历史路线 | [历史演进 TODO](intention/继续TODO.md) |
| [prd](prd/) | 产品愿景、目标、边界、场景和路线图 | [PM 产品规划](prd/PM产品规划.md) |
| [spec](spec/) | 当前系统行为与配置的精确契约 | Device / Tag / Workflow / Alarm / Session / Observability |
| [architecture](architecture/) | 目标系统结构、边界与迁移架构 | [目标架构设计](architecture/架构设计.md) |
| [design](design/) | 当前实现指南、工程化和调试设计 | Native Driver / Debug Console / Engineering / UDL Platform |
| [verification](verification/) | 验证策略、证据与质量门槛 | [验证策略](verification/strategy.md) |

## 当前 Specification

| 文档 | 主题 |
|---|---|
| [Device Capability Catalog](spec/Device-Capability-Catalog.md) | 当前强类型设备能力，仅代表现状，不是目标插件契约 |
| [Device Runtime](spec/Device-Runtime.md) | 当前连接、ResourceId、调度、审计与故障注入 |
| [Tag Data Plane](spec/Tag-Data-Plane.md) | 当前 Tag 上下行、质量与轮询 |
| [Workflow Trace & Session](spec/Workflow-Trace-And-Session.md) | 当前运行轨迹、互锁、Session 与历史 |
| [Alarm System](spec/Alarm-System.md) | 当前报警、锁存、确认、屏蔽与历史 |
| [Observability](spec/Observability.md) | 当前滚动日志和事件接线 |
| [Error Code Catalog](spec/Error-Code-Catalog.md) | 当前统一设备错误码 |
| [Driver Plugin Contracts v0.1](spec/Plugin-Contracts-v0.1.md) | 目标描述式 Package/Capability/Invocation 契约与 JSON Schema |
| [Contract Registry v0.1](spec/Contract-Registry-v0.1.md) | 描述加载、语义校验、版本注册与运行值校验 |
| [Package and Instance Catalog v0.1](spec/Package-And-Instance-Catalog-v0.1.md) | 包发现、描述哈希、实例、Alias 与脱敏快照 |
| [Resource Scheduling and Audit v0.1](spec/Resource-Scheduling-And-Audit-v0.1.md) | Resource Lease、RetryGuard 与脱敏 Audit |
| [Generic Invoker and Conformance v0.1](spec/Generic-Invoker-And-Conformance-v0.1.md) | 统一调用、结果语义与驱动 Conformance Kit |
| [Driver Host and IPC v0.1](spec/Driver-Host-IPC-v0.1.md) | 独立进程、Named Pipes、Heartbeat 与崩溃语义 |
| [First Simulator Package v0.1](spec/First-Simulator-Package-v0.1.md) | 公开 SDK、独立 Simulator 包与全链路故障验证 |
| [Dynamic Driver Debug v0.1](spec/Dynamic-Driver-Debug-v0.1.md) | 可见 Plugin Debug Tab、动态参数、Property/Event 与真实启动证据 |
| [Remaining Simulator Packages v0.1](spec/Remaining-Simulator-Packages-v0.1.md) | Laser/OpticalSwitch 全量迁移、不同 Schema 与故障恢复 |
| [Native Inline Power Meter v0.1](spec/Native-Inline-Power-Meter-v0.1.md) | Native 独立包、生命周期与内联协议证据边界 |
| [UDL Optical Driver v0.1](spec/Udl-Optical-Driver-v0.1.md) | x86 UDL 包、COM/stub 证据与真机 Blocked 状态 |
| [App Shell Design System v0.1](spec/App-Shell-Design-System-v0.1.md) | 工位设计系统、DockPanel Shell、诊断区与高 DPI 验证 |
| [Generic Tag Bridge v0.1](spec/Generic-Tag-Bridge-v0.1.md) | Property/Event → Tag/Alarm、质量语义、Supersede 与 Secret 脱敏 |
| [Plugin Debug UX v0.1](spec/Plugin-Debug-UX-v0.1.md) | 驱动选择、搜索、即时校验、历史、诊断中心与脱敏导出 |
| [Station Flow Contracts v0.1](spec/Station-Flow-Contracts-v0.1.md) | DAG、Binding、Alias、Station Bundle、Schema 与发布校验 |
| [Station Flow Compiler v0.1](spec/Station-Flow-Compiler-v0.1.md) | 驱动/Schema/单位校验、稳定拓扑、资源冲突与 PlanHash |
| [Station Flow Runtime v0.1](spec/Station-Flow-Runtime-v0.1.md) | RunContext、NodeTrace、顺序执行、Workflow 复用与重试语义 |
| [Station Flow MVP v0.1](spec/Station-Flow-Mvp-v0.1.md) | 跨驱动 Golden Flow、Session 上下文、Alarm 互锁、补传与历史 |
| [Station Flow Advanced v0.1](spec/Station-Flow-Advanced-v0.1.md) | 并行/Join、ResourceKey 锁、SubFlow、补偿与父子 Trace |
| [Station Bundle Publishing v0.1](spec/Station-Bundle-Publishing-v0.1.md) | 不可变 Release、兼容性报告、激活、回滚与启动时 Plan |
| [Station Studio HMI v0.1](spec/Station-Studio-HMI-v0.1.md) | Structured/Canvas 编辑、生产 HMI、运行中版本冻结与真实验收 |
| [Semantic Profiles v0.1](spec/Semantic-Profiles-v0.1.md) | 真实契约派生、替换影响分析、发布告警与跨驱动替换证据 |
| [Security / Secret / Trust v0.1](spec/Security-Secret-Trust-v0.1.md) | RBAC、SecretRef、DPAPI、包/Bundle 哈希签名与审计 |

## 当前设计与工程指南

- [Adding Native Driver](design/Adding-Native-Driver.md)：当前旧设备栈的 Native 扩展示例，不是目标驱动包规范
- [Device Debug Console](design/Device-Debug-Console.md)：当前固定 Capability 调试台
- [UDL Device Platform](design/UDL-Device-Platform-README.md)：当前进程内 UDL 设备平台
- [Engineering](design/Engineering.md)：当前工位脚手架、发布、CI 与上传工程化

## 关联工程资产

- [Decisions / ADR](../decisions/)：为什么做出长期决策
- [Tasks](../tasks/)：每次工程变更的意图、范围和验收证据
- [Knowledge](../knowledge/)：辅助知识和历史输入
- [Evals](../evals/)：Agent 路由与系统质量评测
- [Agent Operating Contract](../AGENTS.md)：如何检索、执行和验证
