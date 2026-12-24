using System.Text.Json;
using System.Xml.Linq;
using Device.DriverHost;
using Device.Plugin.Contracts;
using Device.Plugin.Runtime;

namespace Simulator.PowerMeter.Driver.Tests;

public sealed class PowerMeterPackageTests
{
    [Fact]
    public void DriverPackage_ReferencesOnlyPublicSdkAndContracts()
    {
        var projectPath = Path.Combine(
            FindRepositoryRoot(),
            "drivers",
            "Simulator.PowerMeter",
            "Simulator.PowerMeter.Driver.csproj");
        var references = XDocument.Load(projectPath)
            .Descendants("ProjectReference")
            .Select(element => Path.GetFileNameWithoutExtension(element.Attribute("Include")!.Value))
            .ToArray();

        Assert.Equal(2, references.Length);
        Assert.Contains("Device.Plugin.Contracts", references);
        Assert.Contains("Device.Driver.Sdk", references);
        Assert.DoesNotContain("Device.Plugin.Runtime", references);
        Assert.DoesNotContain("Device.DriverHost", references);
        Assert.DoesNotContain("Device.Simulators", references);
    }

    [Fact]
    public async Task ExternalPackage_CompletesFullGenericInvokerLifecycle()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var supervisor = new DriverHostSupervisor(CreateStartInfo());
        await using var _ = supervisor;
        var endpoint = await supervisor.StartAsync(timeout.Token);
        var fixture = CreateFixture();
        var instance = fixture.Instance;
        Assert.True((await endpoint.ConnectAsync(instance, timeout.Token)).Success);

        var first = await fixture.Invoker.InvokeAsync(
            Request("power.read", "{\"channel\":0}"),
            endpoint,
            timeout.Token);
        Assert.Equal(InvocationStatus.Succeeded, first.Status);
        Assert.Equal(-10, first.Output!.Value.GetProperty("value").GetDouble());

        var set = await fixture.Invoker.InvokeAsync(
            Request("wavelength.set", "{\"wavelengthNm\":1551}"),
            endpoint,
            timeout.Token);
        Assert.Equal(InvocationStatus.Succeeded, set.Status);

        var second = await fixture.Invoker.InvokeAsync(
            Request("power.read", "{\"channel\":0}"),
            endpoint,
            timeout.Token);
        Assert.Equal(1551, second.Output!.Value.GetProperty("wavelengthNm").GetDouble());

        DriverEventEnvelope? received = null;
        await foreach (var envelope in endpoint.SubscribeAsync(instance, ["health.changed"], timeout.Token))
        {
            received = envelope;
            break;
        }

        Assert.NotNull(received);
        Assert.Equal("online", received.Payload.GetProperty("state").GetString());
        Assert.True(fixture.Auditor.GetRecent().Count >= 3);
        Assert.True((await endpoint.DisconnectAsync(instance, timeout.Token)).Success);
    }

    [Fact]
    public async Task ExternalPackage_ConformanceRunnerPassesWithoutSpecialController()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var supervisor = new DriverHostSupervisor(CreateStartInfo());
        await using var _ = supervisor;
        var endpoint = await supervisor.StartAsync(timeout.Token);
        var fixture = CreateFixture();
        var runner = new DriverConformanceRunner(fixture.Invoker);

        var report = await runner.RunAsync(fixture.Instance, endpoint, controller: null, timeout.Token);

        Assert.True(report.Succeeded);
        Assert.Contains(report.Checks, check => check.Name == "events" && check.Status == ConformanceCheckStatus.Passed);
        Assert.Contains(report.Checks, check => check.Name == "invalid-output" && check.Status == ConformanceCheckStatus.Skipped);
        Assert.Contains(report.Checks, check => check.Name == "timeout" && check.Status == ConformanceCheckStatus.Skipped);
    }

    [Fact]
    public async Task ExternalPackage_ForceOfflineReturnsOffline()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var supervisor = new DriverHostSupervisor(CreateStartInfo(("SIMULATOR_FORCE_OFFLINE", "true")));
        await using var _ = supervisor;
        var endpoint = await supervisor.StartAsync(timeout.Token);
        var fixture = CreateFixture();

        var result = await fixture.Invoker.InvokeAsync(Request("power.read", "{\"channel\":0}"), endpoint, timeout.Token);

        Assert.Equal(InvocationStatus.Failed, result.Status);
        Assert.Equal(InvocationErrorCode.Offline, result.Error!.Code);
    }

    [Fact]
    public async Task ExternalPackage_FailNextFailsOnceThenRecovers()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var supervisor = new DriverHostSupervisor(CreateStartInfo(("SIMULATOR_FAIL_NEXT_COUNT", "1")));
        await using var _ = supervisor;
        var endpoint = await supervisor.StartAsync(timeout.Token);
        var fixture = CreateFixture();

        var failed = await fixture.Invoker.InvokeAsync(Request("power.read", "{\"channel\":0}"), endpoint, timeout.Token);
        var recovered = await fixture.Invoker.InvokeAsync(Request("power.read", "{\"channel\":0}"), endpoint, timeout.Token);

        Assert.Equal(InvocationStatus.Failed, failed.Status);
        Assert.Equal(InvocationErrorCode.DriverError, failed.Error!.Code);
        Assert.Equal(InvocationStatus.Succeeded, recovered.Status);
    }

    [Fact]
    public async Task ExternalPackage_CorruptReadingReturnsDriverErrorInsteadOfInvalidJsonNumber()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var supervisor = new DriverHostSupervisor(CreateStartInfo(("SIMULATOR_CORRUPT_POWER_READING", "true")));
        await using var _ = supervisor;
        var endpoint = await supervisor.StartAsync(timeout.Token);
        var fixture = CreateFixture();

        var result = await fixture.Invoker.InvokeAsync(Request("power.read", "{\"channel\":0}"), endpoint, timeout.Token);

        Assert.Equal(InvocationStatus.Failed, result.Status);
        Assert.Equal(InvocationErrorCode.DriverError, result.Error!.Code);
        Assert.Contains("NaN", result.Error.Message);
    }

    [Fact]
    public async Task ExternalPackage_FixedDelayBecomesUnknownTimeout()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var supervisor = new DriverHostSupervisor(CreateStartInfo(("SIMULATOR_FIXED_DELAY_MS", "150")));
        await using var _ = supervisor;
        var endpoint = await supervisor.StartAsync(timeout.Token);
        var fixture = CreateFixture();

        var result = await fixture.Invoker.InvokeAsync(
            Request("power.read", "{\"channel\":0}", DateTimeOffset.UtcNow.AddMilliseconds(30)),
            endpoint,
            timeout.Token);

        Assert.Equal(InvocationStatus.TimedOut, result.Status);
        Assert.Equal(CompletionCertainty.Unknown, result.Completion);
    }

    private static DriverHostStartInfo CreateStartInfo(params (string Name, string Value)[] environment)
    {
        var pipeName = "simulator-power-meter-" + Guid.NewGuid().ToString("N");
        var driverPath = Path.Combine(AppContext.BaseDirectory, "Simulator.PowerMeter.Driver.exe");
        var manifestPath = Path.Combine(AppContext.BaseDirectory, "Packages", "Simulator.PowerMeter.Driver.manifest.json");
        return new DriverHostStartInfo(
            driverPath,
            $"--pipe \"{pipeName}\" --manifest \"{manifestPath}\"",
            pipeName,
            "simulator.power-meter",
            "1.0.0",
            AppContext.BaseDirectory,
            StartupTimeout: TimeSpan.FromSeconds(5),
            ConnectionTimeout: TimeSpan.FromMilliseconds(300),
            HeartbeatInterval: TimeSpan.FromMilliseconds(500),
            Environment: environment.ToDictionary(pair => pair.Name, pair => pair.Value));
    }

    private static InvokerFixture CreateFixture()
    {
        var catalog = new DriverPackageCatalog();
        catalog.Scan(Path.Combine(AppContext.BaseDirectory, "Packages"));
        var instances = new DeviceInstanceRegistry(catalog);
        var instance = instances.Register(new DeviceInstanceDefinition("PM-01", "simulator.power-meter", "1.0.0"));
        var scheduler = new ResourceScheduler();
        var auditor = new InMemoryControlOperationAuditor();
        return new InvokerFixture(instance, new GenericInvoker(instances, scheduler, auditor), auditor);
    }

    private static InvokeRequest Request(string actionId, string arguments, DateTimeOffset? deadline = null) =>
        new(
            Guid.NewGuid().ToString("N"),
            "PM-01",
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

    private sealed record InvokerFixture(
        DeviceInstance Instance,
        GenericInvoker Invoker,
        InMemoryControlOperationAuditor Auditor);
}
