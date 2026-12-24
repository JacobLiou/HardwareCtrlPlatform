# Device Debug Console

Hsl-style capability debug tab inside `Station.App` (**Devices**).

## Features

- Device list from `Devices:Entries`
- Panels by `DeviceType`: `OpticalPowerMeter` / `LaserSource` / `OpticalSwitch`
- Lifecycle: Connect / Disconnect / Reconnect (`IDeviceConnection`)
- Live Tags: periodic uplink + write downlink (`ITagStore` / `ITagWriter`)
  - Auto-refresh every 250ms (`DispatcherTimer`); manual **Refresh Tags**
  - Per-row quality light (Good / Bad / Stale → green / red / orange, `Station.Shell.StatusLight`)
  - **Batch write**: type a value per writable row → **Write All** (sequential, per-tag result log)
  - Single write via the row-level **W** button or by selecting a row
- **Trend**: selecting a numeric tag plots its rolling history
  (`Station.Shell.TrendChart`, ring buffer 240 samples ≈ 60s at 250ms tick; **Clear Trend** resets)
  - Only `Good`-quality numeric samples are recorded; repeats between ticks are skipped
- Downlink: SetWavelength, Output, SwitchTo
- Uplink: Health, ReadPower (point read; no auto-poll on capability panel)
- Audit: recent command rows from `IDeviceCommandAuditor`
- All IO via `CapabilityProxyFactory` + `Device.Client` proxies (Tags go through same client)

## Run

```powershell
dotnet run --project src/Station.App/Station.App.csproj -p:PlatformTarget=x86
```

See also `docs/spec/Device-Runtime.md`, `docs/spec/Tag-Data-Plane.md`.
