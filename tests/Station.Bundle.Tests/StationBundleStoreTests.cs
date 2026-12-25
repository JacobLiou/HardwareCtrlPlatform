using System.Runtime.CompilerServices;
using System.Text.Json;
using Device.Plugin.Contracts;
using Device.Plugin.Runtime;
using Station.Flow;
using Station.Flow.Contracts;

namespace Station.Bundle.Tests;

public sealed class StationBundleStoreTests
{
    [Fact]
    public async Task PublishActivateRollback_RestoresPreviousImmutableRelease()
    {
        var (store, root) = CreateStore();
        try
        {
            var v1 = await store.PublishAsync(SampleBundle(), Resolver, "tester");
            await store.ActivateAsync("ST-01", "1.0.0", "tester");
            var v2 = await store.PublishAsync(SampleBundle("1.1.0", 1600), Resolver, "tester");
            await store.ActivateAsync("ST-01", "1.1.0", "tester");

            var rolledBack = await store.RollbackAsync("ST-01", "1.0.0", "tester");
            var active = await store.GetActiveReleaseAsync("ST-01");
            var history = await store.ReadHistoryAsync("ST-01");
            var releases = await store.ListAsync("ST-01");

            Assert.Equal("1.0.0", rolledBack.Version);
            Assert.Equal("1.0.0", active!.Version);
            Assert.Equal("1.1.0", active.RollbackOfVersion);
            Assert.Equal(v1.BundleSha256, active.BundleSha256);
            Assert.NotEqual(v1.BundleSha256, v2.BundleSha256);
            Assert.Equal(2, releases.Count);
            Assert.Contains(history, entry => entry.Action == StationBundleHistoryAction.RolledBack && entry.RollbackOfVersion == "1.1.0");
            var activeBundle = await store.GetActiveAsync("ST-01");
            Assert.Equal("1.0.0", activeBundle!.Version);
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public async Task PublishSameVersionSameHash_IsIdempotent()
    {
        var (store, root) = CreateStore();
        try
        {
            var bundle = SampleBundle();
            var first = await store.PublishAsync(bundle, Resolver, "tester");
            var second = await store.PublishAsync(bundle, Resolver, "tester");

            Assert.Equal(first.BundleSha256, second.BundleSha256);
            Assert.Single(await store.ListAsync("ST-01"));
            Assert.Single(await store.ReadHistoryAsync("ST-01"));
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public async Task PublishSameVersionDifferentHash_IsRejected()
    {
        var (store, root) = CreateStore();
        try
        {
            var bundle = SampleBundle();
            await store.PublishAsync(bundle, Resolver, "tester");

            await Assert.ThrowsAsync<StationBundleVersionConflictException>(() =>
                store.PublishAsync(bundle with { DisplayName = "Changed" }, Resolver, "tester"));
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public async Task RollbackUnknownVersion_IsRejected()
    {
        var (store, root) = CreateStore();
        try
        {
            await store.PublishAsync(SampleBundle(), Resolver, "tester");
            await store.ActivateAsync("ST-01", "1.0.0", "tester");

            await Assert.ThrowsAsync<FileNotFoundException>(() => store.RollbackAsync("ST-01", "9.9.9", "tester"));
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public async Task TamperedBundle_CannotActivate()
    {
        var (store, root) = CreateStore();
        try
        {
            await store.PublishAsync(SampleBundle(), Resolver, "tester");
            var bundlePath = Path.Combine(root, "ST-01", "versions", "1.0.0", "station-bundle.json");
            await File.AppendAllTextAsync(bundlePath, " ");

            await Assert.ThrowsAsync<InvalidDataException>(() => store.ActivateAsync("ST-01", "1.0.0", "tester"));
            Assert.Null(await store.GetActiveReleaseAsync("ST-01"));
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public async Task TamperedExecutionPlan_IsRejected()
    {
        var (store, root) = CreateStore();
        try
        {
            await store.PublishAsync(SampleBundle(), Resolver, "tester");
            var planPath = Path.Combine(root, "ST-01", "versions", "1.0.0", "execution-plan-station-power-1.0.0.json");
            var json = await File.ReadAllTextAsync(planPath);
            await File.WriteAllTextAsync(planPath, json.Replace("1550", "1600"));

            await Assert.ThrowsAsync<InvalidDataException>(() =>
                store.GetExecutionPlanAsync("ST-01", "1.0.0", "station-power", "1.0.0"));
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public async Task CompatibilityReport_ContainsDriverLocksAndPlanHashes()
    {
        var (store, root) = CreateStore();
        try
        {
            await store.PublishAsync(SampleBundle(), Resolver, "tester");
            var report = await store.GetCompatibilityReportAsync("ST-01", "1.0.0");

            Assert.True(report.Compatible);
            Assert.Equal(2, report.DriverPackages.Count);
            Assert.Single(report.PlanHashes);
            Assert.Equal(64, report.BundleSha256.Length);
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public async Task ActivationFailure_KeepsPreviousActiveRelease()
    {
        var (store, root) = CreateStore();
        try
        {
            await store.PublishAsync(SampleBundle(), Resolver, "tester");
            await store.ActivateAsync("ST-01", "1.0.0", "tester");
            await store.PublishAsync(SampleBundle("1.1.0", 1600), Resolver, "tester");
            var bundlePath = Path.Combine(root, "ST-01", "versions", "1.1.0", "station-bundle.json");
            await File.AppendAllTextAsync(bundlePath, " ");

            await Assert.ThrowsAsync<InvalidDataException>(() => store.ActivateAsync("ST-01", "1.1.0", "tester"));
            var active = await store.GetActiveReleaseAsync("ST-01");
            Assert.Equal("1.0.0", active!.Version);
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public async Task ActiveRun_UsesStartingPlanAfterLaterRelease()
    {
        var (store, root) = CreateStore();
        try
        {
            await store.PublishAsync(SampleBundle(), Resolver, "tester");
            var startingPlan = await store.GetExecutionPlanAsync("ST-01", "1.0.0", "station-power", "1.0.0");
            await store.ActivateAsync("ST-01", "1.0.0", "tester");
            await store.PublishAsync(SampleBundle("1.1.0", 1600), Resolver, "tester");
            await store.ActivateAsync("ST-01", "1.1.0", "tester");

            var catalog = new DriverPackageCatalog();
            catalog.Scan(Path.Combine(AppContext.BaseDirectory, "Packages"));
            var instances = new DeviceInstanceRegistry(catalog);
            instances.Register(new DeviceInstanceDefinition("PM-01", "simulator.power-meter", "1.0.0"));
            instances.Register(new DeviceInstanceDefinition("TLS-01", "simulator.laser-source", "1.0.0"));
            var endpoint = new RecordingEndpoint();
            var runtime = new FlowRuntime(
                new GenericInvoker(instances, new ResourceScheduler(), new InMemoryControlOperationAuditor()),
                _ => endpoint);
            var result = await runtime.RunAsync(startingPlan!, FlowRunContext.ForPlan(startingPlan!));

            Assert.Equal(FlowRunStatus.Succeeded, result.Status);
            var set = Assert.Single(endpoint.Requests, request => request.ActionId == "wavelength.set");
            Assert.Equal(1550, set.Arguments.GetProperty("wavelengthNm").GetDouble());
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public async Task PublishRejectsPathTraversal()
    {
        var (store, root) = CreateStore();
        try
        {
            var bundle = SampleBundle() with { Version = "../escape" };
            await Assert.ThrowsAsync<ArgumentException>(() => store.PublishAsync(bundle, Resolver, "tester"));
        }
        finally
        {
            Delete(root);
        }
    }

    [Fact]
    public async Task ConcurrentPublishSameVersion_IsIdempotent()
    {
        var (store, root) = CreateStore();
        try
        {
            var bundle = SampleBundle();
            var first = store.PublishAsync(bundle, Resolver, "tester");
            var second = store.PublishAsync(bundle, Resolver, "tester");
            var publications = await Task.WhenAll(first, second);

            Assert.Equal(publications[0].BundleSha256, publications[1].BundleSha256);
            Assert.Single(await store.ListAsync("ST-01"));
        }
        finally
        {
            Delete(root);
        }
    }

    private static (StationBundleFileStore Store, string Root) CreateStore()
    {
        var root = Path.Combine(Path.GetTempPath(), "bundle-store-" + Guid.NewGuid().ToString("N"));
        return (new StationBundleFileStore(root), root);
    }

    private static DriverCapabilityDocument? Resolver(string driverId, string version)
    {
        var catalog = new DriverPackageCatalog();
        catalog.Scan(Path.Combine(AppContext.BaseDirectory, "Packages"));
        return catalog.GetRequired(driverId, version).Contract.Capabilities;
    }

    private static StationBundle SampleBundle(string version = "1.0.0", double wavelengthNm = 1550)
    {
        var flow = new FlowDefinition(
            "station-power",
            "1.0.0",
            "start",
            [
                new FlowNode("start", FlowNodeKind.Start, NextNodeId: "read"),
                new FlowNode(
                    "read",
                    FlowNodeKind.Action,
                    DeviceAlias: "METER_A",
                    ActionId: "power.read",
                    InputBindings: [new FlowBinding("channel", FlowBindingSource.Literal, Value: JsonSerializer.SerializeToElement(0))],
                    OutputBindings: new Dictionary<string, string> { ["value"] = "powerValue" },
                    NextNodeId: "set"),
                new FlowNode(
                    "set",
                    FlowNodeKind.Action,
                    DeviceAlias: "METER_A",
                    ActionId: "wavelength.set",
                    InputBindings: [new FlowBinding("wavelengthNm", FlowBindingSource.Recipe, SourcePath: "wavelengthNm")],
                    NextNodeId: "laser"),
                new FlowNode(
                    "laser",
                    FlowNodeKind.Action,
                    DeviceAlias: "LASER_A",
                    ActionId: "output.set",
                    InputBindings: [new FlowBinding("enabled", FlowBindingSource.Literal, Value: JsonSerializer.SerializeToElement(true))],
                    NextNodeId: "end"),
                new FlowNode("end", FlowNodeKind.End)
            ]);
        return new StationBundle(
            "ST-01",
            version,
            "Version Test",
            [
                new DriverPackageLock("simulator.power-meter", "1.0.0", "0.1", new string('a', 64)),
                new DriverPackageLock("simulator.laser-source", "1.0.0", "0.1", new string('b', 64))
            ],
            [
                new StationInstanceDefinition("PM-01", "simulator.power-meter", "1.0.0"),
                new StationInstanceDefinition("TLS-01", "simulator.laser-source", "1.0.0")
            ],
            [flow],
            [new Station.Flow.Contracts.DeviceAliasBinding("METER_A", "PM-01"), new Station.Flow.Contracts.DeviceAliasBinding("LASER_A", "TLS-01")],
            [new StationTagDefinition("PM-01.Power", "power.reading")],
            [new AlarmRuleDefinition("PowerHigh", "PM-01.Power", AlarmRuleKind.Threshold, AlarmRuleComparator.Above, High: -15)],
            [new RecipeDefinition(
                "default",
                "1.0.0",
                new Dictionary<string, ValueSchema> { ["wavelengthNm"] = new(SchemaType.Number, Unit: "nm") },
                new Dictionary<string, JsonElement?> { ["wavelengthNm"] = JsonSerializer.SerializeToElement(wavelengthNm) })],
            [new ViewDefinition("main", "flow", "Main")],
            [new SecretReference("udl-token", "Environment", "UDL_TOKEN")]);
    }

    private static void Delete(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private sealed class RecordingEndpoint : IDriverEndpoint
    {
        public List<InvokeRequest> Requests { get; } = [];

        public Task<DriverLifecycleResult> ConnectAsync(DeviceInstance instance, CancellationToken cancellationToken) =>
            Task.FromResult(DriverLifecycleResult.Connected());

        public Task<DriverLifecycleResult> DisconnectAsync(DeviceInstance instance, CancellationToken cancellationToken) =>
            Task.FromResult(DriverLifecycleResult.Disconnected());

        public Task<DriverHealthSnapshot> GetHealthAsync(DeviceInstance instance, CancellationToken cancellationToken) =>
            Task.FromResult(new DriverHealthSnapshot(DeviceInstanceState.Online, true, "ok", DateTimeOffset.UtcNow));

        public Task<InvocationResult> InvokeAsync(InvokeRequest request, DeviceInstance instance, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var output = request.ActionId == "power.read"
                ? JsonSerializer.SerializeToElement(new { value = -10.0, unit = "dBm", wavelengthNm = 1550.0 })
                : JsonSerializer.SerializeToElement(new { });
            return Task.FromResult(InvocationResult.Succeeded(request.RequestId, output, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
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
