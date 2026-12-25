using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Xml.Linq;
using Device.Contracts.Common;
using Device.Contracts.Tags;
using Device.DriverHost;
using Device.Integration.Plugin;
using Device.Plugin.Contracts;
using Device.Plugin.Runtime;
using Device.Tags;
using Station.Alarms;

namespace Device.Integration.Plugin.Tests;

public sealed class GenericTagBridgeTests
{
    [Fact]
    public void IntegrationProject_UsesOnlyContractsAndPluginRuntime()
    {
        var projectPath = Path.Combine(
            FindRepositoryRoot(),
            "src",
            "Device.Integration.Plugin",
            "Device.Integration.Plugin.csproj");
        var references = XDocument.Load(projectPath)
            .Descendants("ProjectReference")
            .Select(element => Path.GetFileNameWithoutExtension(element.Attribute("Include")!.Value))
            .ToArray();

        Assert.Equal(2, references.Length);
        Assert.Contains("Device.Contracts", references);
        Assert.Contains("Device.Plugin.Runtime", references);
        Assert.DoesNotContain("Device.Client", references);
        Assert.DoesNotContain("Device.Server", references);
        Assert.DoesNotContain("Device.Simulators", references);
    }

    [Fact]
    public async Task Bridge_PublishesGoodPropertyAndDrivesExistingAlarmEngine()
    {
        await using var fixture = await StartFixtureAsync();
        var alarms = new AlarmEngine(fixture.Store, new[]
        {
            new AlarmDefinition
            {
                AlarmId = "PowerHigh",
                SourceTagId = "PM-01.Power",
                Kind = AlarmKind.Threshold,
                Comparator = AlarmComparator.Above,
                High = -15,
                Latching = false
            }
        });
        await fixture.Bridge.StartAsync();

        await WaitUntilAsync(() => fixture.Store.TryGet("PM-01.Power", out var tag) && tag!.Quality == TagQuality.Good, TimeSpan.FromSeconds(3));

        var snapshot = fixture.Store.Snapshot().Single(tag => tag.TagId == "PM-01.Power");
        Assert.Equal(-10, Convert.ToDouble(snapshot.Value));
        Assert.Contains(alarms.ActiveAlarms, alarm => alarm.Definition.AlarmId == "PowerHigh");
    }

    [Fact]
    public async Task Bridge_PublishesHealthEventAsGoodTag()
    {
        await using var fixture = await StartFixtureAsync();
        await fixture.Bridge.StartAsync();

        try
        {
            await WaitUntilAsync(() => fixture.Store.TryGet("PM-01.State", out var tag) && tag!.Quality == TagQuality.Good, TimeSpan.FromSeconds(3));
        }
        catch (TimeoutException)
        {
            throw new TimeoutException(JsonSerializer.Serialize(fixture.Store.Snapshot()));
        }

        Assert.Equal("online", fixture.Store.Snapshot().Single(tag => tag.TagId == "PM-01.State").Value);
    }

    [Fact]
    public async Task CompositeWriter_RoutesPluginWriteAndLeavesOtherTagsToLegacyWriter()
    {
        await using var fixture = await StartFixtureAsync();
        await fixture.Bridge.StartAsync();
        var legacy = new RecordingLegacyWriter();
        var writer = new CompositeTagWriter(legacy, fixture.Bridge);

        var result = await writer.WriteAsync("PM-01.Wavelength", 1551, CancellationToken.None);
        Assert.True(result.Success, result.Message);
        var read = await fixture.Invoker.ReadPropertyAsync(
            new PropertyReadRequest("REQ-WAVE", "PM-01", "wavelength.setting", new InvocationContext(InvocationCallerKind.Debug)),
            fixture.Endpoint,
            CancellationToken.None);
        Assert.Equal(1551, read.Output!.Value.GetDouble());
        Assert.Empty(legacy.Calls);

        var delegated = await writer.WriteAsync("OTHER", 1, CancellationToken.None);
        Assert.True(delegated.Success);
        Assert.Single(legacy.Calls);
        Assert.Equal("OTHER", legacy.Calls[0]);
    }

    [Fact]
    public async Task Bridge_TimeoutPublishesStaleQuality()
    {
        await using var fixture = await StartFixtureAsync(("SIMULATOR_FIXED_DELAY_MS", "200"));
        await fixture.Bridge.StartAsync();

        await WaitUntilAsync(() => fixture.Store.TryGet("PM-01.Power", out var tag) && tag!.Quality == TagQuality.Stale, TimeSpan.FromSeconds(3));

        var snapshot = fixture.Store.Snapshot().Single(tag => tag.TagId == "PM-01.Power");
        Assert.Equal(TagQuality.Stale, snapshot.Quality);
        Assert.Contains("stopped waiting", snapshot.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SanitizeMessage_RemovesSecretReferences()
    {
        await using var fixture = await StartFixtureAsync();
        var instance = fixture.Instance with
        {
            Definition = fixture.Instance.Definition with
            {
                SecretReferences = new Dictionary<string, string> { ["token"] = "secret-value" }
            }
        };

        var sanitized = GenericTagBridge.SanitizeMessage(instance, "token=secret-value");

        Assert.Equal("token=***", sanitized);
        Assert.DoesNotContain("secret-value", sanitized);
    }

    [Fact]
    public async Task Bridge_EventOverflowPublishesStaleQuality()
    {
        await using var fixture = await StartFixtureAsync(endpointOverride: new BurstEndpoint());
        await fixture.Bridge.StartAsync();
        TagSnapshot? overflow = null;
        await WaitUntilAsync(
            () =>
            {
                if (!fixture.Store.TryGet("PM-01.State", out var tag) ||
                    tag!.Quality != TagQuality.Stale ||
                    tag.Message?.Contains("overflow", StringComparison.OrdinalIgnoreCase) != true)
                {
                    return false;
                }

                overflow = tag;
                return true;
            },
            TimeSpan.FromSeconds(3));

        Assert.NotNull(overflow);
        Assert.Contains("overflow", overflow.Message);
    }

    private static async Task<BridgeFixture> StartFixtureAsync(
        (string Name, string Value)? environment = null,
        IDriverEndpoint? endpointOverride = null)
    {
        var supervisor = new DriverHostSupervisor(CreateStartInfo(environment));
        var endpoint = endpointOverride ?? await supervisor.StartAsync();
        var catalog = new DriverPackageCatalog();
        catalog.Scan(Path.Combine(AppContext.BaseDirectory, "Packages"));
        var instances = new DeviceInstanceRegistry(catalog);
        var instance = instances.Register(new DeviceInstanceDefinition("PM-01", "simulator.power-meter", "1.0.0"));
        var invoker = new GenericInvoker(instances, new ResourceScheduler(), new InMemoryControlOperationAuditor());
        var options = new PluginTagBridgeOptions(
            [
                new PluginTagDefinition("PM-01.Power", "power.reading", TagAccess.Read, 100, 500, 100, "dBm", true, "value"),
                new PluginTagDefinition("PM-01.Wavelength", "wavelength.setting", TagAccess.ReadWrite, 50, 500, 5000, "nm")
            ],
            [new PluginEventTagDefinition("PM-01.State", "health.changed", "state", null, true)]);
        var store = new InMemoryTagStore();
        var bridge = new GenericTagBridge(options, store);
        bridge.Attach(instance, invoker, endpoint);
        return new BridgeFixture(instance, invoker, endpoint, bridge, store, supervisor);
    }

    private static DriverHostStartInfo CreateStartInfo((string Name, string Value)? environment)
    {
        var pipeName = "tag-bridge-" + Guid.NewGuid().ToString("N");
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
            Environment: environment is null
                ? new Dictionary<string, string>()
                : new Dictionary<string, string> { [environment.Value.Name] = environment.Value.Value });
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var started = DateTimeOffset.UtcNow;
        while (!condition())
        {
            if (DateTimeOffset.UtcNow - started > timeout)
            {
                throw new TimeoutException("Condition was not satisfied before timeout.");
            }

            await Task.Delay(20);
        }
    }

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

    private sealed record BridgeFixture(
        DeviceInstance Instance,
        GenericInvoker Invoker,
        IDriverEndpoint Endpoint,
        GenericTagBridge Bridge,
        InMemoryTagStore Store,
        DriverHostSupervisor Supervisor) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await Bridge.StopAsync();
            await Supervisor.StopAsync();
        }
    }

    private sealed class RecordingLegacyWriter : ITagWriter
    {
        public List<string> Calls { get; } = [];
        public Task<DeviceResult> WriteAsync(string tagId, object? value, CancellationToken cancellationToken)
        {
            Calls.Add(tagId);
            return Task.FromResult(DeviceResult.Ok(tagId));
        }
    }

    private sealed class BurstEndpoint : IDriverEndpoint
    {
        public Task<DriverLifecycleResult> ConnectAsync(DeviceInstance instance, CancellationToken cancellationToken) =>
            Task.FromResult(DriverLifecycleResult.Connected());

        public Task<DriverLifecycleResult> DisconnectAsync(DeviceInstance instance, CancellationToken cancellationToken) =>
            Task.FromResult(DriverLifecycleResult.Disconnected());

        public Task<DriverHealthSnapshot> GetHealthAsync(DeviceInstance instance, CancellationToken cancellationToken) =>
            Task.FromResult(new DriverHealthSnapshot(DeviceInstanceState.Online, true, "ok", DateTimeOffset.UtcNow));

        public Task<InvocationResult> InvokeAsync(InvokeRequest request, DeviceInstance instance, CancellationToken cancellationToken) =>
            Task.FromResult(InvocationResult.Failed(request.RequestId, new InvocationError(InvocationErrorCode.NotSupported, "not used"), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));

        public Task<InvocationResult> CancelAsync(CancelInvocationRequest request, DeviceInstance instance, CancellationToken cancellationToken) =>
            Task.FromResult(InvocationResult.Cancelled(request.RequestId, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));

        public async IAsyncEnumerable<DriverEventEnvelope> SubscribeAsync(
            DeviceInstance instance,
            IReadOnlyCollection<string> eventIds,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            for (var index = 0; index < 100000; index++)
            {
                yield return new DriverEventEnvelope(
                    instance.Definition.InstanceId,
                    "health.changed",
                    JsonSerializer.SerializeToElement(new { state = "online" }, PluginJson.Options),
                    DateTimeOffset.UtcNow);
            }
        }
    }
}
