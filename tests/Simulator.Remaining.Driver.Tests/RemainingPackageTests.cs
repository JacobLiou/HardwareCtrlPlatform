using System.Text.Json;
using System.Xml.Linq;
using Device.DriverHost;
using Device.Plugin.Contracts;
using Device.Plugin.Runtime;

namespace Simulator.Remaining.Driver.Tests;

public sealed class RemainingPackageTests
{
    [Fact]
    public void RemainingPackages_ReferenceOnlyPublicSdkAndContracts()
    {
        var root = FindRepositoryRoot();
        foreach (var driver in new[] { "Simulator.LaserSource", "Simulator.OpticalSwitch" })
        {
            var projectPath = Path.Combine(root, "drivers", driver, driver + ".Driver.csproj");
            var references = XDocument.Load(projectPath)
                .Descendants("ProjectReference")
                .Select(element => Path.GetFileNameWithoutExtension(element.Attribute("Include")!.Value))
                .ToArray();
            Assert.Equal(2, references.Length);
            Assert.Contains("Device.Plugin.Contracts", references);
            Assert.Contains("Device.Driver.Sdk", references);
            Assert.DoesNotContain("Device.Plugin.Runtime", references);
            Assert.DoesNotContain("Device.DriverHost", references);
        }
    }

    [Fact]
    public void DriverRoot_DiscoversAllThreeSimulatorFamiliesWithoutCoreChanges()
    {
        var catalog = new DriverPackageCatalog();
        catalog.Scan(Path.Combine(FindRepositoryRoot(), "drivers"));

        Assert.Equal(4, catalog.Count);
        Assert.NotNull(catalog.GetRequired("simulator.power-meter", "1.0.0"));
        Assert.NotNull(catalog.GetRequired("simulator.laser-source", "1.0.0"));
        Assert.NotNull(catalog.GetRequired("simulator.optical-switch", "1.0.0"));
        Assert.NotNull(catalog.GetRequired("native.inline-power-meter", "1.0.0"));
    }

    [Fact]
    public async Task LaserSource_ControlsWavelengthAndOutputWithBoundProperties()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var supervisor = new DriverHostSupervisor(CreateStartInfo("simulator.laser-source", "Simulator.LaserSource.Driver", "LaserSource"));
        await using var _ = supervisor;
        var endpoint = await supervisor.StartAsync(timeout.Token);
        var fixture = CreateFixture("simulator.laser-source", "TLS-01", "LaserSource");
        Assert.True((await endpoint.ConnectAsync(fixture.Instance, timeout.Token)).Success);

        var wavelength = await fixture.Invoker.InvokeAsync(
            Request("TLS-01", "wavelength.set", "{\"wavelengthNm\":1551}"), endpoint, timeout.Token);
        var output = await fixture.Invoker.InvokeAsync(
            Request("TLS-01", "output.set", "{\"enabled\":true}"), endpoint, timeout.Token);
        Assert.Equal(InvocationStatus.Succeeded, wavelength.Status);
        Assert.Equal(InvocationStatus.Succeeded, output.Status);

        var state = await fixture.Invoker.InvokeAsync(Request("TLS-01", "state.read", "{}"), endpoint, timeout.Token);
        Assert.Equal(1551, state.Output!.Value.GetProperty("wavelengthNm").GetDouble());
        Assert.True(state.Output.Value.GetProperty("outputEnabled").GetBoolean());

        var wavelengthProperty = await fixture.Invoker.ReadPropertyAsync(
            new PropertyReadRequest("REQ-WAVELENGTH", "TLS-01", "wavelength.current", new InvocationContext(InvocationCallerKind.Debug)),
            endpoint,
            timeout.Token);
        var outputProperty = await fixture.Invoker.ReadPropertyAsync(
            new PropertyReadRequest("REQ-OUTPUT", "TLS-01", "output.current", new InvocationContext(InvocationCallerKind.Debug)),
            endpoint,
            timeout.Token);
        Assert.Equal(1551, wavelengthProperty.Output!.Value.GetDouble());
        Assert.True(outputProperty.Output!.Value.GetBoolean());
    }

    [Fact]
    public async Task OpticalSwitch_ChangesAndReadsPathWithBoundProperty()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var supervisor = new DriverHostSupervisor(CreateStartInfo("simulator.optical-switch", "Simulator.OpticalSwitch.Driver", "OpticalSwitch"));
        await using var _ = supervisor;
        var endpoint = await supervisor.StartAsync(timeout.Token);
        var fixture = CreateFixture("simulator.optical-switch", "OSW-01", "OpticalSwitch");
        Assert.True((await endpoint.ConnectAsync(fixture.Instance, timeout.Token)).Success);

        var result = await fixture.Invoker.InvokeAsync(
            Request("OSW-01", "path.switch", "{\"inputPort\":1,\"outputPort\":2}"), endpoint, timeout.Token);
        Assert.Equal(InvocationStatus.Succeeded, result.Status);

        var state = await fixture.Invoker.ReadPropertyAsync(
            new PropertyReadRequest("REQ-PATH", "OSW-01", "path.current", new InvocationContext(InvocationCallerKind.Debug)),
            endpoint,
            timeout.Token);
        Assert.Equal(1, state.Output!.Value.GetProperty("inputPort").GetInt32());
        Assert.Equal(2, state.Output.Value.GetProperty("outputPort").GetInt32());
    }

    [Fact]
    public async Task RemainingPackages_ConformancePassesWithDifferentShapes()
    {
        foreach (var driver in new[]
        {
            ("simulator.laser-source", "Simulator.LaserSource.Driver", "TLS-01", "LaserSource"),
            ("simulator.optical-switch", "Simulator.OpticalSwitch.Driver", "OSW-01", "OpticalSwitch")
        })
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var supervisor = new DriverHostSupervisor(CreateStartInfo(driver.Item1, driver.Item2, driver.Item4));
            await using var _ = supervisor;
            var endpoint = await supervisor.StartAsync(timeout.Token);
            var fixture = CreateFixture(driver.Item1, driver.Item3, driver.Item4);
            var runner = new DriverConformanceRunner(fixture.Invoker);

            var report = await runner.RunAsync(fixture.Instance, endpoint, controller: null, cancellationToken: timeout.Token);

            Assert.True(report.Succeeded);
            Assert.Contains(report.Checks, check => check.Name == "events" && check.Status == ConformanceCheckStatus.Passed);
        }
    }

    [Fact]
    public async Task RemainingPackages_ForceOfflineAndFailNextBehaveConsistently()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var offlineHost = new DriverHostSupervisor(CreateStartInfo(
            "simulator.laser-source",
            "Simulator.LaserSource.Driver",
            "LaserSource",
            ("SIMULATOR_FORCE_OFFLINE", "true")));
        await using var _ = offlineHost;
        var offlineEndpoint = await offlineHost.StartAsync(timeout.Token);
        var offlineFixture = CreateFixture("simulator.laser-source", "TLS-01", "LaserSource");
        var offline = await offlineFixture.Invoker.InvokeAsync(
            Request("TLS-01", "state.read", "{}"), offlineEndpoint, timeout.Token);
        Assert.Equal(InvocationErrorCode.Offline, offline.Error!.Code);

        var failHost = new DriverHostSupervisor(CreateStartInfo(
            "simulator.optical-switch",
            "Simulator.OpticalSwitch.Driver",
            "OpticalSwitch",
            ("SIMULATOR_FAIL_NEXT_COUNT", "1")));
        await using var __ = failHost;
        var failEndpoint = await failHost.StartAsync(timeout.Token);
        var failFixture = CreateFixture("simulator.optical-switch", "OSW-01", "OpticalSwitch");
        var failed = await failFixture.Invoker.InvokeAsync(
            Request("OSW-01", "state.read", "{}"), failEndpoint, timeout.Token);
        var recovered = await failFixture.Invoker.InvokeAsync(
            Request("OSW-01", "state.read", "{}"), failEndpoint, timeout.Token);
        Assert.Equal(InvocationStatus.Failed, failed.Status);
        Assert.Equal(InvocationStatus.Succeeded, recovered.Status);
    }

    [Fact]
    public async Task RemainingPackages_FixedDelayBecomesUnknownTimeout()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var supervisor = new DriverHostSupervisor(CreateStartInfo(
            "simulator.optical-switch",
            "Simulator.OpticalSwitch.Driver",
            "OpticalSwitch",
            ("SIMULATOR_FIXED_DELAY_MS", "150")));
        await using var _ = supervisor;
        var endpoint = await supervisor.StartAsync(timeout.Token);
        var fixture = CreateFixture("simulator.optical-switch", "OSW-01", "OpticalSwitch");

        var result = await fixture.Invoker.InvokeAsync(
            Request("OSW-01", "state.read", "{}", DateTimeOffset.UtcNow.AddMilliseconds(30)),
            endpoint,
            timeout.Token);

        Assert.Equal(InvocationStatus.TimedOut, result.Status);
        Assert.Equal(CompletionCertainty.Unknown, result.Completion);
    }

    private static DriverHostStartInfo CreateStartInfo(
        string driverId,
        string entryPoint,
        string packageFolder,
        params (string Name, string Value)[] environment)
    {
        var pipeName = driverId + "-" + Guid.NewGuid().ToString("N");
        var driverPath = Path.Combine(AppContext.BaseDirectory, entryPoint + ".exe");
        var manifestPath = Path.Combine(AppContext.BaseDirectory, "Packages", packageFolder, entryPoint + ".manifest.json");
        return new DriverHostStartInfo(
            driverPath,
            $"--pipe \"{pipeName}\" --manifest \"{manifestPath}\"",
            pipeName,
            driverId,
            "1.0.0",
            AppContext.BaseDirectory,
            StartupTimeout: TimeSpan.FromSeconds(5),
            ConnectionTimeout: TimeSpan.FromMilliseconds(300),
            HeartbeatInterval: TimeSpan.FromMilliseconds(500),
            Environment: environment.ToDictionary(pair => pair.Name, pair => pair.Value));
    }

    private static InvokerFixture CreateFixture(string driverId, string instanceId, string packageFolder)
    {
        var catalog = new DriverPackageCatalog();
        catalog.Scan(Path.Combine(AppContext.BaseDirectory, "Packages", packageFolder));
        var instances = new DeviceInstanceRegistry(catalog);
        var instance = instances.Register(new DeviceInstanceDefinition(instanceId, driverId, "1.0.0"));
        var scheduler = new ResourceScheduler();
        var auditor = new InMemoryControlOperationAuditor();
        return new InvokerFixture(instance, new GenericInvoker(instances, scheduler, auditor));
    }

    private static InvokeRequest Request(string instanceId, string actionId, string arguments, DateTimeOffset? deadline = null) =>
        new(
            Guid.NewGuid().ToString("N"),
            instanceId,
            actionId,
            JsonDocument.Parse(arguments).RootElement.Clone(),
            new InvocationContext(InvocationCallerKind.Debug),
            deadline);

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
