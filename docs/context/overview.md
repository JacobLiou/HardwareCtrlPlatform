# Overview

## What this repo is

`HardwareCtrlPlatform` is a **scaffold** for station control / HMI software:

- Device capabilities over company **UDL**
- Observable **workflow** kernel (steps / traces / interlocks)
- Local-first **session** persistence (pending → uploaded)
- Copyable **Station.App** template

It is intentionally free of product station business logic.

## Tech stack

| Item | Choice |
|------|--------|
| Runtime | .NET 8 |
| UI | WPF (`Station.App`, `net8.0-windows`) |
| MVVM | CommunityToolkit.Mvvm |
| Hosting | Microsoft.Extensions.Hosting |
| Device COM | UDL2 (`Device.Drivers.Udl`), process **x86** |
| Tests | xUnit |

## Architecture

```text
┌──────────────────── Station.App (WPF template) ────────────────────┐
│  MainViewModel ──► IStationWorkflow (TemplateStationWorkflow)      │
│    Steps / RunLog / Interlock / Session text                       │
│  Station.Shell: StatusLight / AlarmBanner / TrendChart + theme     │
└─────────────────────────────┬────────────────────────────────────┘
                              │
┌─────────────────────────────▼────────────────────────────────────┐
│ Station.Workflow                                                   │
│  StationWorkflowBase · StepRunner · Trace · Interlock · Fault/Reset │
└─────────────────────────────┬────────────────────────────────────┘
┌─────────────────────────────▼────────────────────────────────────┐
│ Station.Session — SessionRecorder → JSON (pending / uploaded)      │
└───────────────────────────────────────────────────────────────────┘

┌──────────────────────── Device platform ───────────────────────────┐
│ Contracts (capabilities) ← Client ← Server ← Drivers/Simulators    │
│ UDL COM lives only in Device.Drivers.Udl                           │
└───────────────────────────────────────────────────────────────────┘
```

## Projects

| Project | Responsibility |
|---------|----------------|
| `Device.Contracts` | `IDevice`, health/result/error, capability interfaces |
| `Device.Server` | Registry, command executor, in-process runtime |
| `Device.Client` | Commands + proxies + in-memory client |
| `Device.Drivers.Udl` | UDL2 COM adapters for capabilities |
| `Device.Drivers.Samples` | Native/inline sample driver |
| `Device.Hosting` | Config + composite resolver + lifecycle + Tag DI + `AddDevicePlatform` |
| `Device.Tags` | Tag registry, poller, writer adapters, in-memory store |
| `Device.Simulators` | Simulator devices + fault injection + `SimulatorPlatformFactory` |
| `Station.Shell` | WPF control library: `StatusLight` / `AlarmBanner` / `TrendChart` + `StationTheme` |
| `Station.Observability` | Date-rolled file log provider + `AddStationFileLogging` (BCL, no Serilog) |
| `Station.Alarms` | Alarm rules (threshold / quality) + latching engine + start interlock |
| `Station.Workflow` | Workflow shell: steps / traces / interlocks / cancel / timeout / Fault / Reset |
| `Station.Session` | `SessionRecord` + JSON store (pending→uploaded) + `SessionRecorder` |
| `Station.App` | WPF station template |

## Important types

| Type | Where | Role |
|------|-------|------|
| `ITagStore` / `ITagWriter` | `Device.Contracts` | Tag uplink store / downlink writes |
| `TagPollerHostedService` | `Device.Tags` | Periodic Capability poll |
| `IDeviceConnection` | `Device.Contracts` | Connect / Disconnect / Reconnect |
| `IDeviceCommandAuditor` | `Device.Contracts` | Command audit sink |
| `IDevicePlatformLifecycle` | `Device.Hosting` | ConnectAll / DisconnectAll |
| `IOpticalPowerMeter` / `ILaserSource` / `IOpticalSwitch` | `Device.Contracts` | Capability contracts |
| `CompositeDriverResolver` | `Device.Hosting` | Simulator / Udl / Native routing |
| `AddDevicePlatform` | `Device.Hosting` | DI bootstrap from `Devices` config (fail-fast cross-ref validation) |
| `DevicePlatformValidation` / `AlarmPlatformValidation` | `Device.Hosting` / `Station.Alarms` | Startup config validation: required fields, duplicates, Tag→Device + Alarm→Tag cross refs |
| `InMemoryUdlServerClient` | `Device.Client` | In-proc bridge to runtime (+ audit) |
| `StationWorkflowBase` | `Station.Workflow` | Abort / timeout / Fault / Reset / traces / interlocks |
| `WorkflowStepRunner` | `Station.Workflow` | Per-step timeout + bounded retry + step trace events |
| `WorkflowStepTrace` / `WorkflowRunTrace` | `Station.Workflow` | Observable step / run execution records |
| `IWorkflowInterlock` | `Station.Workflow` | Start gate (rejects Start with reasons) |
| `IStationWorkflow` | `Station.Workflow` | Station use-case surface |
| `TemplateStationWorkflow` | `Station.App` | SelfTest → Sample → Report template flow |
| `TagsReadyInterlock` | `Station.App` | Sample interlock: ≥1 Good-quality tag |
| `SessionRecorder` / `ISessionStore` | `Station.Session` | Run → session record → pending (Json files or SQLite) |
| `SqliteSessionStore` | `Station.Session` | SQLite `sessions.db` store (P13): `Session:Store` = Json \| Sqlite, optional legacy JSON import |
| `ISessionHistoryStore` | `Station.Session` | Read-only history: pending + uploaded merged, newest first |
| `IUploadGateway` / `SessionUploadDispatcher` | `Station.Session` | Idempotent outbound upload + bounded retry + retransmission |
| `HttpUploadGateway` | `Station.Session` | Generic configurable REST gateway (P14): `Upload:Gateway` = File \| Http |
| `StatusLight` / `AlarmBanner` / `TrendChart` | `Station.Shell` | Themed status light / alarm banner / trend chart (BCL only) |
| `StationFileLoggerProvider` / `AddStationFileLogging` | `Station.Observability` | Date-rolled file logging (`StationLog` config; BCL only) |
| `LoggingDeviceCommandAuditor` | `Device.Server` | Mirrors every device command audit entry into structured logging |
| `AlarmEngine` / `AlarmDefinition` | `Station.Alarms` | Tag threshold / quality rules, latching + acknowledge + shelving |
| `IAlarmHistoryStore` / `AlarmHistoryRecorder` | `Station.Alarms` | JSONL alarm history (query + trigger statistics) |
| `NoActiveAlarmsInterlock` | `Station.Alarms` | Start gate: rejects Start while blocking alarms are active |
| `MainViewModel` | `Station.App` | Start / Abort / Reset + step list / run log / session text |
| `SessionHistoryViewModel` | `Station.App` | Sessions tab: history list + step / measurement detail |
| `DeviceDebugViewModel` | `Station.App` | Hsl-style device debug console |
| `CapabilityProxyFactory` | `Device.Client` | DeviceType → capability proxy |

## Docs

- [Device Capability Catalog](../spec/Device-Capability-Catalog.md)
- [Device Runtime](../spec/Device-Runtime.md)
- [Tag Data Plane](../spec/Tag-Data-Plane.md)
- [Workflow Trace and Session](../spec/Workflow-Trace-And-Session.md)
- [Alarm System](../spec/Alarm-System.md)
- [Observability](../spec/Observability.md)
- [Engineering](../design/Engineering.md)
- [UDL Device Platform](../design/UDL-Device-Platform-README.md)
- [Error Code Catalog](../spec/Error-Code-Catalog.md)
- [Adding Native Driver](../design/Adding-Native-Driver.md)
- [Device Debug Console](../design/Device-Debug-Console.md)
