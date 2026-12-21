# HardwareCtrlPlatform — agent / developer constraints

Personal reusable platform for **quickly scaffolding station HMI / workstation control software**.

## Positioning

- Reuse company **UDL** behind capability interfaces (`Device.Contracts` + `Device.Drivers.Udl`).
- Provide a **Workflow empty shell** (`Station.Workflow`) and a **copyable WPF template** (`Station.App`).
- No product-specific process (no invented MES fields, no fake device commands).
- Prefer Simulator for development; pin **x86** when using UDL2 COM.
- Workflow stability (BCL only, **no Polly**): Abort cancels cooperatively → Idle; step/run timeout or exception → Fault; Reset clears Fault → Idle. Use `StationWorkflowBase` + `WorkflowStepRunner`.
- Run observability (P5): `WorkflowStepTrace`/`WorkflowRunTrace` + `StepTraceChanged`/`RunCompleted` events; interlocks via `IWorkflowInterlock` (Start rejected → `WorkflowStartRejectedException`, state stays Idle). See `docs/Workflow-Trace-And-Session.md`.
- Session persistence (P5): `SessionRecorder` subscribes `RunCompleted` → `SessionRecord` → JSON pending/uploaded (`Station.Session`, local save before any upload). No Polly for device IO in this layer.
- Alarm system (P7 + P10): config `Alarms` → `AlarmEngine` (threshold / quality rules, latching, ack, shelving) → `NoActiveAlarmsInterlock` rejects Start while blocking alarms are active; every transition persists to JSONL history with query + trigger statistics. See `docs/Alarm-System.md`.
- Outbound upload (P8): `IUploadGateway` (idempotent by SessionId) + `SessionUploadDispatcher` (bounded retry, pending retransmission). `FileUploadGateway` = MES stand-in. See `docs/Engineering.md`.
- File logging (P9): `Station.Observability` date-rolled `StationLog` provider (`AddStationFileLogging`, BCL only — no Serilog); Workflow / Alarm / Session / device command audit events land in `logs/station-yyyyMMdd.log`. See `docs/Observability.md`.
- Config validation (P11): `DevicePlatformValidation` (Devices/Tags + Tag→Device cross ref) and `AlarmPlatformValidation` (Alarms + Alarm→Tag cross ref) fail fast in `Add*` / at App startup (aggregated, every error at once). Config is **frozen at startup** (`reloadOnChange: false`) — edit + restart is the boundary.
- Session history (P12): read-only `ISessionHistoryStore` (pending + uploaded merged, newest first, corrupt files skipped) backs the App `Sessions` tab (`SessionHistoryViewModel`): step / measurement detail per run, auto-refresh on save / upload.
- Session storage (P13): `Session:Store` selects `Json` (default) | `Sqlite` (single `sessions.db`, template default; uploaded = `UploadedAtUtc` column; timestamps stored UTC; optional `Session:ImportPendingJsonFrom` one-shot legacy JSON import, idempotent + never blocks startup). Unknown values fail fast in `AddStationSession`.
- Upload gateway (P14): `Upload:Gateway` selects `File` (default stand-in) | `Http` (`HttpUploadGateway`: URL / headers / success codes / idempotency header configurable, session JSON sent verbatim — never invent MES fields; a real MES adapter stays a dedicated `IUploadGateway` once its document exists). Unknown values / missing URL fail fast in `AddSessionUpload`.
- Startup hardening: `StationSingleInstanceGuard` (no double launch), startup failures → error dialog + `LogCritical` (never an async-void crash), `await _host.StartAsync()` so hosted services (tag poller, alarm history recorder, upload dispatcher, legacy import) actually run, `ConnectAllAsync` aggregates every device failure / thrown driver exception into one error, `OnExit` best-effort. Build is zero-warning (`TreatWarningsAsErrors`).
- Device runtime (P3): `IDeviceConnection` lifecycle, `ResourceId ?? DeviceId` serial scheduling, command audit at client dispatch, Simulator `Devices:FaultInjection`. See `docs/Device-Runtime.md`. No Polly for device IO in this layer.
- Tag data plane (P4): config Tags → `ITagStore` / `ITagWriter` + Hosting poller. See `docs/Tag-Data-Plane.md`.

## Layering

```text
Station.App -> Station.Workflow / Station.Session / Station.Shell / Station.Alarms / Station.Observability
Station.App -> Device.Hosting
Station.Session -> Station.Workflow
Station.Alarms -> Station.Workflow + Device.Contracts
Device.Hosting -> Device.Client / Simulators / Drivers.Udl / Drivers.Samples / Server / Contracts
```

- View / ViewModel: display + call `IStationWorkflow`. No COM / UDL ProgID in UI.
- Shell controls (`Station.Shell`): `StatusLight` / `AlarmBanner` / `TrendChart` + `StationTheme.xaml` (merge in `App.xaml`; pure WPF, no device references).
- Alarms (`Station.Alarms`): `AddAlarmPlatform` + `AlarmEngine` (threshold / quality rules, latching, ack) + `NoActiveAlarmsInterlock`. See `docs/Alarm-System.md`.
- Device wiring: `AddDevicePlatform` + `Devices:Entries` (`Simulator` | `Udl` | `Native`).
- When UDL is incomplete: implement a **Native** driver (see `docs/Adding-Native-Driver.md`).
- Workflow: explicit states; cancel / timeout / Fault via `StationWorkflowBase` (no Polly).
- Session: `AddStationSession` + `SessionRecorder` (records every run; pending → uploaded).
- Outbound upload (P8): `AddSessionUpload` + `IUploadGateway` (idempotent by SessionId) + `SessionUploadDispatcher` (bounded retry, retransmit pending). `FileUploadGateway` is the MES stand-in — never invent MES fields in the platform. See `docs/Engineering.md`.
- Engineering: `New-Station.ps1` (scaffold station from template) + `Publish-Station.ps1` (win-x86 publish) + CI. See `docs/Engineering.md`.
- Drivers and COM stay under `Device.Drivers.*` / Hosting composition only.

## Stack

- .NET 8, WPF (`net8.0-windows`) for `Station.App`
- CommunityToolkit.Mvvm, Microsoft.Extensions.Hosting
- Default host architecture: **x86** (`PlatformTarget=x86`, publish RID `win-x86`) because UDL2 COM is win32

- Reliability baseline (when you add real stations): Spec outside UI; local save before upload; bounded retries; never invent unknown UDL/MES contracts.

## Verify

```powershell
dotnet build HardwareCtrlTool.sln
dotnet test HardwareCtrlTool.sln
```
