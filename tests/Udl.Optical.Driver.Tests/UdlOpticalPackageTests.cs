using System.Text.Json;
using System.Xml.Linq;
using Device.DriverHost;
using Device.Plugin.Contracts;
using Device.Plugin.Runtime;

namespace Udl.Optical.Driver.Tests;

public sealed class UdlOpticalPackageTests
{
    [Fact]
    public void UdlPackage_ReferencesOnlyPublicSdkContractsAndVendorInterop()
    {
        var projectPath = Path.Combine(FindRepositoryRoot(), "drivers", "Udl.Optical", "Udl.Optical.Driver.csproj");
        var references = XDocument.Load(projectPath)
            .Descendants("ProjectReference")
            .Select(element => Path.GetFileNameWithoutExtension(element.Attribute("Include")!.Value))
            .ToArray();

        Assert.Equal(2, references.Length);
        Assert.Contains("Device.Plugin.Contracts", references);
        Assert.Contains("Device.Driver.Sdk", references);
        Assert.DoesNotContain("Device.Plugin.Runtime", references);
        Assert.DoesNotContain("Device.Drivers.Udl", references);
        Assert.DoesNotContain("Device.DriverHost", references);
    }

    [Fact]
    public void DriverRoot_DiscoversAllFiveDriverFamilies()
    {
        var catalog = new DriverPackageCatalog();
        catalog.Scan(Path.Combine(FindRepositoryRoot(), "drivers"));

        Assert.Equal(5, catalog.Count);
        Assert.NotNull(catalog.GetRequired("udl.optical", "1.0.0"));
    }

    [Fact]
    public async Task ExternalUdlPackage_StubPowerMeterUsesConfirmedCommands()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var supervisor = new DriverHostSupervisor(CreateStartInfo("udl.optical", "PM-UDL", "Udl.Optical.Driver"));
        await using var _ = supervisor;
        var endpoint = await supervisor.StartAsync(timeout.Token);
        var fixture = CreateFixture("udl.optical", "PM-UDL");
        Assert.True((await endpoint.ConnectAsync(fixture.Instance, timeout.Token)).Success);

        var initial = await fixture.Invoker.InvokeAsync(Request("PM-UDL", "power.read", "{\"channel\":0}"), endpoint, timeout.Token);
        Assert.Equal(InvocationStatus.Succeeded, initial.Status);
        Assert.Equal(-10, initial.Output!.Value.GetProperty("value").GetDouble());

        var set = await fixture.Invoker.InvokeAsync(Request("PM-UDL", "wavelength.set", "{\"wavelengthNm\":1551}"), endpoint, timeout.Token);
        Assert.Equal(InvocationStatus.Succeeded, set.Status);
        var changed = await fixture.Invoker.InvokeAsync(Request("PM-UDL", "power.read", "{\"channel\":0}"), endpoint, timeout.Token);
        Assert.Equal(1551, changed.Output!.Value.GetProperty("wavelengthNm").GetDouble());

        var health = await fixture.Invoker.ReadPropertyAsync(
            new PropertyReadRequest("REQ-HEALTH", "PM-UDL", "health.current", new InvocationContext(InvocationCallerKind.Debug)),
            endpoint,
            timeout.Token);
        Assert.True(health.Output!.Value.GetProperty("isHealthy").GetBoolean());
    }

    [Fact]
    public async Task ExternalUdlPackage_StubLaserAndSwitchStateChangesAreVisible()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var supervisor = new DriverHostSupervisor(CreateStartInfo("udl.optical", "TLS-UDL", "Udl.Optical.Driver"));
        await using var _ = supervisor;
        var endpoint = await supervisor.StartAsync(timeout.Token);
        var fixture = CreateFixture("udl.optical", "TLS-UDL");
        Assert.True((await endpoint.ConnectAsync(fixture.Instance, timeout.Token)).Success);

        var output = await fixture.Invoker.InvokeAsync(Request("TLS-UDL", "output.set", "{\"enabled\":true}"), endpoint, timeout.Token);
        Assert.Equal(InvocationStatus.Succeeded, output.Status);
        var state = await fixture.Invoker.InvokeAsync(Request("TLS-UDL", "state.read", "{}"), endpoint, timeout.Token);
        Assert.True(state.Output!.Value.GetProperty("outputEnabled").GetBoolean());

        var switchFixture = CreateFixture("udl.optical", "OSW-UDL");
        var path = await switchFixture.Invoker.InvokeAsync(Request("OSW-UDL", "path.switch", "{\"inputPort\":1,\"outputPort\":2}"), endpoint, timeout.Token);
        Assert.Equal(InvocationStatus.Succeeded, path.Status);
        var pathState = await switchFixture.Invoker.InvokeAsync(Request("OSW-UDL", "state.read", "{}"), endpoint, timeout.Token);
        Assert.Equal(1, pathState.Output!.Value.GetProperty("inputPort").GetInt32());
        Assert.Equal(2, pathState.Output.Value.GetProperty("outputPort").GetInt32());
    }

    [Fact]
    public async Task ExternalUdlPackage_StubBackendErrorMapsToDriverError()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var supervisor = new DriverHostSupervisor(CreateStartInfo(
            "udl.optical",
            "PM-UDL",
            "Udl.Optical.Driver",
            ("UDL_STUB_ERROR", "NO DEVICE")));
        await using var _ = supervisor;
        var endpoint = await supervisor.StartAsync(timeout.Token);
        var fixture = CreateFixture("udl.optical", "PM-UDL");
        Assert.True((await endpoint.ConnectAsync(fixture.Instance, timeout.Token)).Success);

        var result = await fixture.Invoker.InvokeAsync(Request("PM-UDL", "power.read", "{\"channel\":0}"), endpoint, timeout.Token);

        Assert.Equal(InvocationStatus.Failed, result.Status);
        Assert.Equal(InvocationErrorCode.DriverError, result.Error!.Code);
        Assert.Contains("NO DEVICE", result.Error.Message);
    }

    [Fact]
    public void RealComBackend_MissingConfigFailsFastWithExplicitEvidence()
    {
        var previous = Environment.GetEnvironmentVariable("UDL_BACKEND");
        Environment.SetEnvironmentVariable("UDL_BACKEND", "com");
        try
        {
            var exception = Assert.Throws<FileNotFoundException>(() => UdlBackendFactory.Create());
            Assert.Contains("UDLConfig.xml", exception.Message);
        }
        finally
        {
            Environment.SetEnvironmentVariable("UDL_BACKEND", previous);
        }
    }

    [Fact]
    public async Task ExternalUdlPackage_ConformanceRunnerPassesForPowerMeter()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var supervisor = new DriverHostSupervisor(CreateStartInfo("udl.optical", "PM-UDL", "Udl.Optical.Driver"));
        await using var _ = supervisor;
        var endpoint = await supervisor.StartAsync(timeout.Token);
        var fixture = CreateFixture("udl.optical", "PM-UDL");
        var runner = new DriverConformanceRunner(fixture.Invoker);

        var report = await runner.RunAsync(fixture.Instance, endpoint, controller: null, cancellationToken: timeout.Token);

        Assert.True(report.Succeeded);
        Assert.Contains(report.Checks, check => check.Name == "events" && check.Status == ConformanceCheckStatus.Passed);
    }

    private static DriverHostStartInfo CreateStartInfo(
        string driverId,
        string instanceId,
        string entryPoint,
        params (string Name, string Value)[] environment)
    {
        var pipeName = "udl-optical-" + Guid.NewGuid().ToString("N");
        var driverPath = Path.Combine(AppContext.BaseDirectory, entryPoint + ".exe");
        var manifestPath = Path.Combine(AppContext.BaseDirectory, "Packages", "UdlOptical", "Udl.Optical.Driver.manifest.json");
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
            Environment: environment
                .Append((Name: "UDL_BACKEND", Value: "stub"))
                .ToDictionary(pair => pair.Name, pair => pair.Value));
    }

    private static InvokerFixture CreateFixture(string driverId, string instanceId)
    {
        var catalog = new DriverPackageCatalog();
        catalog.Scan(Path.Combine(AppContext.BaseDirectory, "Packages", "UdlOptical"));
        var instances = new DeviceInstanceRegistry(catalog);
        var instance = instances.Register(new DeviceInstanceDefinition(instanceId, driverId, "1.0.0"));
        var scheduler = new ResourceScheduler();
        var auditor = new InMemoryControlOperationAuditor();
        return new InvokerFixture(instance, new GenericInvoker(instances, scheduler, auditor));
    }

    private static InvokeRequest Request(string instanceId, string actionId, string arguments) =>
        new(
            Guid.NewGuid().ToString("N"),
            instanceId,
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
