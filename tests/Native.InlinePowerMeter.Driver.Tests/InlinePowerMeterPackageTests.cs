using System.Text.Json;
using System.Xml.Linq;
using Device.DriverHost;
using Device.Plugin.Contracts;
using Device.Plugin.Runtime;

namespace Native.InlinePowerMeter.Driver.Tests;

public sealed class InlinePowerMeterPackageTests
{
    [Fact]
    public void NativePackage_ReferencesOnlyPublicSdkAndContracts()
    {
        var projectPath = Path.Combine(
            FindRepositoryRoot(),
            "drivers",
            "Native.InlinePowerMeter",
            "Native.InlinePowerMeter.Driver.csproj");
        var references = XDocument.Load(projectPath)
            .Descendants("ProjectReference")
            .Select(element => Path.GetFileNameWithoutExtension(element.Attribute("Include")!.Value))
            .ToArray();

        Assert.Equal(2, references.Length);
        Assert.Contains("Device.Plugin.Contracts", references);
        Assert.Contains("Device.Driver.Sdk", references);
        Assert.DoesNotContain("Device.Plugin.Runtime", references);
        Assert.DoesNotContain("Device.DriverHost", references);
        Assert.DoesNotContain("Device.Drivers.Samples", references);
    }

    [Fact]
    public void DriverRoot_DiscoversAllFourDriverFamilies()
    {
        var catalog = new DriverPackageCatalog();
        catalog.Scan(Path.Combine(FindRepositoryRoot(), "drivers"));

        Assert.Equal(5, catalog.Count);
        Assert.NotNull(catalog.GetRequired("native.inline-power-meter", "1.0.0"));
    }

    [Fact]
    public async Task NativePackage_OfflineThenConnectSetReadDisconnectAndReconnect()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var supervisor = new DriverHostSupervisor(CreateStartInfo());
        await using var _ = supervisor;
        var endpoint = await supervisor.StartAsync(timeout.Token);
        var fixture = CreateFixture();

        var offline = await fixture.Invoker.InvokeAsync(Request("power.read", "{\"channel\":0}"), endpoint, timeout.Token);
        Assert.Equal(InvocationErrorCode.Offline, offline.Error!.Code);

        Assert.True((await endpoint.ConnectAsync(fixture.Instance, timeout.Token)).Success);
        var initial = await fixture.Invoker.InvokeAsync(Request("power.read", "{\"channel\":0}"), endpoint, timeout.Token);
        Assert.Equal(InvocationStatus.Succeeded, initial.Status);
        Assert.Equal(-11, initial.Output!.Value.GetProperty("value").GetDouble(), 3);

        var set = await fixture.Invoker.InvokeAsync(Request("wavelength.set", "{\"wavelengthNm\":1551}"), endpoint, timeout.Token);
        Assert.Equal(InvocationStatus.Succeeded, set.Status);
        var changed = await fixture.Invoker.InvokeAsync(Request("power.read", "{\"channel\":0}"), endpoint, timeout.Token);
        Assert.Equal(-10.999, changed.Output!.Value.GetProperty("value").GetDouble(), 3);
        Assert.Equal(1551, changed.Output.Value.GetProperty("wavelengthNm").GetDouble());

        Assert.True((await endpoint.DisconnectAsync(fixture.Instance, timeout.Token)).Success);
        var disconnected = await fixture.Invoker.InvokeAsync(Request("power.read", "{\"channel\":0}"), endpoint, timeout.Token);
        Assert.Equal(InvocationErrorCode.Offline, disconnected.Error!.Code);

        Assert.True((await endpoint.ConnectAsync(fixture.Instance, timeout.Token)).Success);
        var reconnected = await fixture.Invoker.InvokeAsync(Request("power.read", "{\"channel\":0}"), endpoint, timeout.Token);
        Assert.Equal(InvocationStatus.Succeeded, reconnected.Status);
    }

    [Fact]
    public async Task NativePackage_InvalidArgumentsAreRejected()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var supervisor = new DriverHostSupervisor(CreateStartInfo());
        await using var _ = supervisor;
        var endpoint = await supervisor.StartAsync(timeout.Token);
        var fixture = CreateFixture();
        Assert.True((await endpoint.ConnectAsync(fixture.Instance, timeout.Token)).Success);

        var channel = await fixture.Invoker.InvokeAsync(Request("power.read", "{\"channel\":-1}"), endpoint, timeout.Token);
        var wavelength = await fixture.Invoker.InvokeAsync(Request("wavelength.set", "{\"wavelengthNm\":0}"), endpoint, timeout.Token);

        Assert.Equal(InvocationErrorCode.InvalidArgument, channel.Error!.Code);
        Assert.Equal(InvocationErrorCode.InvalidArgument, wavelength.Error!.Code);
    }

    [Fact]
    public async Task NativePackage_ConformanceRunnerPasses()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var supervisor = new DriverHostSupervisor(CreateStartInfo());
        await using var _ = supervisor;
        var endpoint = await supervisor.StartAsync(timeout.Token);
        var fixture = CreateFixture();
        var runner = new DriverConformanceRunner(fixture.Invoker);

        var report = await runner.RunAsync(fixture.Instance, endpoint, controller: null, cancellationToken: timeout.Token);

        Assert.True(report.Succeeded);
        Assert.Contains(report.Checks, check => check.Name == "events" && check.Status == ConformanceCheckStatus.Passed);
    }

    private static DriverHostStartInfo CreateStartInfo()
    {
        var pipeName = "native-inline-" + Guid.NewGuid().ToString("N");
        var driverPath = Path.Combine(AppContext.BaseDirectory, "Native.InlinePowerMeter.Driver.exe");
        var manifestPath = Path.Combine(AppContext.BaseDirectory, "Packages", "NativeInline", "Native.InlinePowerMeter.Driver.manifest.json");
        return new DriverHostStartInfo(
            driverPath,
            $"--pipe \"{pipeName}\" --manifest \"{manifestPath}\"",
            pipeName,
            "native.inline-power-meter",
            "1.0.0",
            AppContext.BaseDirectory,
            StartupTimeout: TimeSpan.FromSeconds(5),
            ConnectionTimeout: TimeSpan.FromMilliseconds(300),
            HeartbeatInterval: TimeSpan.FromMilliseconds(500));
    }

    private static InvokerFixture CreateFixture()
    {
        var catalog = new DriverPackageCatalog();
        catalog.Scan(Path.Combine(AppContext.BaseDirectory, "Packages", "NativeInline"));
        var instances = new DeviceInstanceRegistry(catalog);
        var instance = instances.Register(new DeviceInstanceDefinition("NATIVE-PM-01", "native.inline-power-meter", "1.0.0"));
        var scheduler = new ResourceScheduler();
        var auditor = new InMemoryControlOperationAuditor();
        return new InvokerFixture(instance, new GenericInvoker(instances, scheduler, auditor));
    }

    private static InvokeRequest Request(string actionId, string arguments) =>
        new(
            Guid.NewGuid().ToString("N"),
            "NATIVE-PM-01",
            actionId,
            JsonDocument.Parse(arguments).RootElement.Clone(),
            new InvocationContext(InvocationCallerKind.Debug));

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "HardwareCtrlTool.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root.");
    }

    private sealed record InvokerFixture(DeviceInstance Instance, GenericInvoker Invoker);
}
