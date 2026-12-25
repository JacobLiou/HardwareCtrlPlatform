using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Device.Contracts.Tags;
using Device.Plugin.Contracts;
using Device.Plugin.Runtime;
using Device.Tags;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Station.Alarms;
using Station.App.Production;
using Station.Bundle;
using Station.Flow;
using Station.Flow.Contracts;
using Station.Security;
using Station.Session;
using Station.Workflow;

namespace Station.App.Tests;

public sealed class ProductionStudioTests
{
    [Fact]
    public async Task Production_InitializesAndRunsActiveBundle()
    {
        var fixture = CreateFixture();
        try
        {
            await fixture.Production.InitializeAsync();
            await fixture.Studio.InitializeAsync();
            await fixture.Production.StartCommand.ExecuteAsync(null);

            Assert.Contains("1.0.0", fixture.Production.ActiveVersionText);
            Assert.Equal("Idle", fixture.Production.StateText);
            Assert.Contains(fixture.Production.NodeTraces, node => node.NodeId == "laser" && node.Status == FlowNodeStatus.Succeeded);
            Assert.Single(await fixture.SessionStore.ListAsync(new SessionHistoryQuery()));
        }
        finally
        {
            Delete(fixture.Root);
        }
    }

    [Fact]
    public async Task Studio_PublishActivateRollback_UpdatesProductionWhenIdle()
    {
        var fixture = CreateFixture();
        try
        {
            await fixture.Production.InitializeAsync();
            await fixture.Studio.InitializeAsync();
            var next = fixture.Studio.Draft! with
            {
                Version = "1.1.0",
                Recipes = ReplaceWavelength(fixture.Studio.Draft!.Recipes, 1600)
            };
            fixture.Studio.Draft = next;
            fixture.Studio.BundleJson = JsonSerializer.Serialize(next, FlowJson.Options);
            await fixture.Studio.PublishCommand.ExecuteAsync(null);
            fixture.Studio.SelectedRelease = fixture.Studio.Releases.Single(release => release.Version == "1.1.0");
            await fixture.Studio.ActivateCommand.ExecuteAsync(null);
            Assert.Contains("1.1.0", fixture.Production.ActiveVersionText);

            fixture.Studio.SelectedRelease = fixture.Studio.Releases.Single(release => release.Version == "1.0.0");
            await fixture.Studio.RollbackCommand.ExecuteAsync(null);
            Assert.Contains("1.0.0", fixture.Production.ActiveVersionText);
        }
        finally
        {
            Delete(fixture.Root);
        }
    }

    [Fact]
    public async Task Production_ReloadDuringRun_DoesNotChangeStartingPlan()
    {
        var fixture = CreateFixture();
        fixture.Endpoint.DelayMs = 100;
        try
        {
            await fixture.Production.InitializeAsync();
            await fixture.Studio.InitializeAsync();
            var run = fixture.Production.StartCommand.ExecuteAsync(null);
            await Task.Delay(20);
            var next = fixture.Studio.Draft! with
            {
                Version = "1.1.0",
                Recipes = ReplaceWavelength(fixture.Studio.Draft!.Recipes, 1600)
            };
            fixture.Studio.Draft = next;
            fixture.Studio.BundleJson = JsonSerializer.Serialize(next, FlowJson.Options);
            await fixture.Studio.PublishCommand.ExecuteAsync(null);
            fixture.Studio.SelectedRelease = fixture.Studio.Releases.Single(release => release.Version == "1.1.0");
            await fixture.Studio.ActivateCommand.ExecuteAsync(null);
            await run;

            var set = fixture.Endpoint.Requests.Single(request => request.ActionId == "wavelength.set");
            Assert.Equal(1550, set.Arguments.GetProperty("wavelengthNm").GetDouble());
            Assert.Contains("1.1.0", fixture.Production.ActiveVersionText);
        }
        finally
        {
            Delete(fixture.Root);
        }
    }

    [Fact]
    public async Task Studio_StructuredAndCanvasShareFlowAndValidation()
    {
        var fixture = CreateFixture();
        try
        {
            await fixture.Studio.InitializeAsync();
            var read = fixture.Studio.FlowNodes.Single(node => node.NodeId == "read");
            read.ActionId = "power.missing";

            Assert.False(fixture.Studio.ValidateDraft());
            Assert.Contains("power.missing", fixture.Studio.ValidationText);
            Assert.Equal("power.missing", fixture.Studio.CanvasNodes.Single(node => node.NodeId == "read").ActionId);

            read.ActionId = "power.read";
            Assert.True(fixture.Studio.ValidateDraft());
        }
        finally
        {
            Delete(fixture.Root);
        }
    }

    [Fact]
    public async Task Studio_InvalidBundleIsRejectedBeforePublish()
    {
        var fixture = CreateFixture();
        try
        {
            await fixture.Studio.InitializeAsync();
            fixture.Studio.BundleJson = "{}";
            await fixture.Studio.PublishCommand.ExecuteAsync(null);

            Assert.Empty(fixture.Studio.Releases);
            Assert.Contains("StationId", fixture.Studio.ValidationText);
        }
        finally
        {
            Delete(fixture.Root);
        }
    }

    [Fact]
    public async Task Production_AlarmInterlockBlocksAndShelveAllowsStart()
    {
        var fixture = CreateFixture(withAlarm: true);
        try
        {
            await fixture.Production.InitializeAsync();
            fixture.Tags.Publish(new TagSnapshot("PM-01.Power", -10.0, "dBm", TagQuality.Good, DateTimeOffset.UtcNow));
            await fixture.Production.StartCommand.ExecuteAsync(null);

            Assert.Equal("Start rejected", fixture.Production.StatusText);
            Assert.Contains("NoActiveAlarms", fixture.Production.InterlockText);
            fixture.Production.ShelveAlarmsCommand.Execute(null);
            await fixture.Production.StartCommand.ExecuteAsync(null);
            Assert.Equal("Succeeded", fixture.Production.StatusText);
        }
        finally
        {
            Delete(fixture.Root);
        }
    }

    [Fact]
    public async Task Studio_OperatorCannotPublishAndAuditIsWritten()
    {
        var auditPath = Path.Combine(Path.GetTempPath(), "studio-security-" + Guid.NewGuid().ToString("N") + ".jsonl");
        var fixture = CreateFixture(authorization: new OperationAuthorizationPolicy(
            new SecurityAuditLog(auditPath),
            OperatorIdentity.LocalOperator));
        try
        {
            await fixture.Studio.InitializeAsync();
            await fixture.Studio.PublishCommand.ExecuteAsync(null);

            Assert.Empty(fixture.Studio.Releases);
            Assert.Contains("PublishBundle", fixture.Studio.StatusText);
            Assert.Contains("PublishBundle", await File.ReadAllTextAsync(auditPath));
        }
        finally
        {
            Delete(fixture.Root);
            if (File.Exists(auditPath))
            {
                File.Delete(auditPath);
            }
        }
    }

    [Fact]
    public void AlarmEngine_OperatorShelveIsDeniedAndAudited()
    {
        var root = Path.Combine(Path.GetTempPath(), "alarm-security-" + Guid.NewGuid().ToString("N"));
        var auditPath = Path.Combine(root, "security-audit.jsonl");
        try
        {
            var policy = new OperationAuthorizationPolicy(new SecurityAuditLog(auditPath), OperatorIdentity.LocalOperator);
            var tags = new InMemoryTagStore();
            var engine = new AlarmEngine(
                tags,
                new[]
                {
                    new AlarmDefinition
                    {
                        AlarmId = "PowerHigh",
                        SourceTagId = "PM-01.Power",
                        Kind = AlarmKind.Threshold,
                        Comparator = AlarmComparator.Above,
                        High = -15
                    }
                },
                authorization: policy);
            tags.Publish(new TagSnapshot("PM-01.Power", -10.0, "dBm", TagQuality.Good, DateTimeOffset.UtcNow));

            Assert.Throws<OperationAuthorizationException>(() => engine.TryShelve("PowerHigh", TimeSpan.FromSeconds(60)));
            Assert.Single(engine.ActiveAlarms);
            Assert.Contains("ShelveAlarm", File.ReadAllText(auditPath));
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public async Task ProductionDriverHostManager_StartsAndStopsBothDrivers()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Plugin:PackageRoot"] = Path.Combine(FindRepositoryRoot(), "drivers")
            })
            .Build();
        await using var manager = new ProductionDriverHostManager(configuration);
        var plan = new FlowCompiler().Compile(
            FlowContractLoader.LoadBundle(DefaultBundlePath()),
            "station-power",
            "1.0.0",
            manager.ResolveContract);

        await manager.EnsureStartedAsync(plan);
        Assert.Equal(2, manager.ProcessIds.Count);
        await manager.StopAsync();
        Assert.Empty(manager.ProcessIds);
    }

    private static Fixture CreateFixture(bool withAlarm = false, IOperationAuthorizer? authorization = null)
    {
        var root = Path.Combine(Path.GetTempPath(), "production-studio-" + Guid.NewGuid().ToString("N"));
        var endpoint = new RecordingEndpoint();
        var drivers = new FakeDriverEndpoints(endpoint);
        var tags = new InMemoryTagStore();
        var alarmEngine = new AlarmEngine(tags, withAlarm
            ? new[]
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
            }
            : Array.Empty<AlarmDefinition>());
        var sessionOptions = Options.Create(new SessionOptions { RootDirectory = Path.Combine(root, "sessions") });
        var sessionStore = new JsonSessionStore(sessionOptions);
        var bundleStore = new StationBundleFileStore(Path.Combine(root, "bundles"));
        var production = new ProductionStationViewModel(
            bundleStore,
            drivers,
            alarmEngine,
            sessionStore,
            sessionOptions,
            drivers.ResolveContract,
            DefaultBundlePath());
        var studio = new StationStudioViewModel(
            bundleStore,
            production,
            drivers.ResolveContract,
            DefaultBundlePath(),
            authorization: authorization);
        return new Fixture(root, production, studio, endpoint, sessionStore, tags);
    }

    private static IReadOnlyList<RecipeDefinition> ReplaceWavelength(IReadOnlyList<RecipeDefinition>? recipes, double value) =>
        (recipes ?? []).Select(recipe => recipe with
        {
            Defaults = new Dictionary<string, JsonElement?> { ["wavelengthNm"] = JsonSerializer.SerializeToElement(value) }
        }).ToArray();

    private static string DefaultBundlePath() => Path.Combine(
        FindRepositoryRoot(),
        "docs",
        "spec",
        "examples",
        "station-bundle-minimal.json");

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

    private static void Delete(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private sealed record Fixture(
        string Root,
        ProductionStationViewModel Production,
        StationStudioViewModel Studio,
        RecordingEndpoint Endpoint,
        JsonSessionStore SessionStore,
        InMemoryTagStore Tags);

    private sealed class FakeDriverEndpoints(RecordingEndpoint endpoint) : IProductionDriverEndpoints
    {
        public DriverPackageCatalog Catalog { get; } = CreateCatalog();
        public Task EnsureStartedAsync(ExecutionPlan plan, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public IDriverEndpoint GetEndpoint(ResolvedDeviceBinding device) => endpoint;
        public Task StopAsync() => Task.CompletedTask;
        public DriverCapabilityDocument ResolveContract(string driverId, string version) => Catalog.GetRequired(driverId, version).Contract.Capabilities;

        private static DriverPackageCatalog CreateCatalog()
        {
            var catalog = new DriverPackageCatalog();
            catalog.Scan(Path.Combine(FindRepositoryRoot(), "drivers"));
            return catalog;
        }
    }

    private sealed class RecordingEndpoint : IDriverEndpoint
    {
        public int DelayMs { get; set; }
        public List<InvokeRequest> Requests { get; } = [];

        public Task<DriverLifecycleResult> ConnectAsync(DeviceInstance instance, CancellationToken cancellationToken) =>
            Task.FromResult(DriverLifecycleResult.Connected());

        public Task<DriverLifecycleResult> DisconnectAsync(DeviceInstance instance, CancellationToken cancellationToken) =>
            Task.FromResult(DriverLifecycleResult.Disconnected());

        public Task<DriverHealthSnapshot> GetHealthAsync(DeviceInstance instance, CancellationToken cancellationToken) =>
            Task.FromResult(new DriverHealthSnapshot(DeviceInstanceState.Online, true, "ok", DateTimeOffset.UtcNow));

        public async Task<InvocationResult> InvokeAsync(InvokeRequest request, DeviceInstance instance, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (DelayMs > 0)
            {
                await Task.Delay(DelayMs, cancellationToken);
            }

            var output = request.ActionId == "power.read"
                ? JsonSerializer.SerializeToElement(new { value = -10.0, unit = "dBm", wavelengthNm = 1550.0 })
                : JsonSerializer.SerializeToElement(new { });
            return InvocationResult.Succeeded(request.RequestId, output, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        }

        public Task<InvocationResult> CancelAsync(CancelInvocationRequest request, DeviceInstance instance, CancellationToken cancellationToken) =>
            Task.FromResult(InvocationResult.Cancelled(request.RequestId, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));

        public async IAsyncEnumerable<DriverEventEnvelope> SubscribeAsync(
            DeviceInstance instance,
            IReadOnlyCollection<string> eventIds,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            yield break;
        }
    }
}
