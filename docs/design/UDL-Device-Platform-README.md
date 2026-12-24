# UDL Device Platform

In-process device capability + scheduling stack (Contracts, Server, Client, Simulators, UDL2 COM drivers).

Entry solution: `HardwareCtrlTool.sln`.

```powershell
dotnet build HardwareCtrlTool.sln
dotnet test HardwareCtrlTool.sln --filter "FullyQualifiedName~Device."
```

## Providers

| Provider | Driver | Purpose |
|----------|--------|---------|
| `Simulator` | Simulated power meter / laser / switch | No hardware |
| `Udl` | `UdlComPowerMeter` / Laser / Switch | Real `UDL2_ServerLib` |
| `Native` | Sample inline driver | Custom driver example |

Real COM requires `set\UDLConfig.xml` relative to the working directory and an **x86** host process.

## Usage sketch (Simulator)

```csharp
var (_, client) = SimulatorPlatformFactory.Create(
    new DeviceDefinition("PM-01", "OpticalPowerMeter",
        DeviceProviderKind.Simulator, SimulatorDriverResolver.PowerMeterDriver));

var meter = new UdlPowerMeterProxy(client, new DeviceIdentity("PM-01", "OpticalPowerMeter"));
var power = await meter.ReadPowerAsync(channel: 0, CancellationToken.None);
```

## Boundaries

- Station apps depend on `Device.Hosting` (which pulls `Device.Client` + drivers)
- Do not reference `Device.Drivers.Udl` or `Device.Server` directly from UI projects
- Native drivers: see `docs/design/Adding-Native-Driver.md`
- Native handles / COM stay inside Drivers

See also `docs/spec/Device-Capability-Catalog.md` and `docs/spec/Error-Code-Catalog.md`.
