using System.Runtime.CompilerServices;
using System.Text.Json;
using Device.DriverHost;
using Device.Plugin.Contracts;
using Device.Plugin.Runtime;
using Station.Bundle;
using Station.Flow;
using Station.Flow.Contracts;

namespace Station.Semantics.Tests;

public sealed class SemanticReplacementTests
{
    [Fact]
    public void DefaultRegistry_BothPowerMeterDriversAreCompatible()
    {
        var registry = CreateRegistry();
        var simulator = SemanticCompatibilityEvaluator.Evaluate(
            registry.GetProfile(SemanticProfileCatalog.PowerMeterProfileId, SemanticProfileCatalog.ProfileVersion)!,
            registry.GetDriverMapping("simulator.power-meter", "1.0.0")!,
            Resolve("simulator.power-meter", "1.0.0")!);
        var native = SemanticCompatibilityEvaluator.Evaluate(
            registry.GetProfile(SemanticProfileCatalog.PowerMeterProfileId, SemanticProfileCatalog.ProfileVersion)!,
            registry.GetDriverMapping("native.inline-power-meter", "1.0.0")!,
            Resolve("native.inline-power-meter", "1.0.0")!);

        Assert.True(simulator.Compatible, string.Join("; ", simulator.Errors));
        Assert.True(native.Compatible, string.Join("; ", native.Errors));
    }

    [Fact]
    public async Task Replacement_SimulatorToNative_PreservesFlowAndRunsOnBothDrivers()
    {
        var registry = CreateRegistry();
        var bundle = SampleBundle();
        var replacement = DeviceReplacementPlanner.Analyze(
            bundle,
            "METER_A",
            "NATIVE-PM-01",
            registry,
            Resolve);

        Assert.True(replacement.CanApply, string.Join("; ", replacement.Errors));
        Assert.Equal(replacement.FlowStructureHash, replacement.UpdatedFlowStructureHash);
        await using var fixture = await RealFixture.StartAsync();
        var originalPlan = fixture.Compile(bundle);
        var replacementPlan = fixture.Compile(replacement.UpdatedBundle!);
        var originalResult = await fixture.Runtime.RunAsync(originalPlan, FlowRunContext.ForPlan(originalPlan));
        await fixture.NativeEndpoint.ConnectAsync(fixture.NativeInstance, CancellationToken.None);
        var replacementResult = await fixture.Runtime.RunAsync(replacementPlan, FlowRunContext.ForPlan(replacementPlan));

        Assert.Equal(FlowRunStatus.Succeeded, originalResult.Status);
        Assert.Equal(FlowRunStatus.Succeeded, replacementResult.Status);
        Assert.Equal(-10, originalResult.Variables["powerValue"]!.Value.GetDouble());
        Assert.Equal(-11, replacementResult.Variables["powerValue"]!.Value.GetDouble());
        Assert.Equal(originalPlan.Nodes.Select(node => node.NodeId), replacementPlan.Nodes.Select(node => node.NodeId));
    }

    [Fact]
    public void Replacement_UnitMismatchIsBlocked()
    {
        var registry = CreateRegistry();
        var native = Resolve("native.inline-power-meter", "1.0.0")!;
        var incompatible = WithWavelengthUnit(native, "um");
        Assert.Equal("um", incompatible.Actions.Single(action => action.Id == "wavelength.set").Input.Properties!["wavelengthNm"].Unit);
        var profile = registry.GetProfile(SemanticProfileCatalog.PowerMeterProfileId, SemanticProfileCatalog.ProfileVersion)!;
        Assert.Equal("nm", profile.Actions.Single(action => action.SemanticId == "wavelength.set").Input.Properties!["wavelengthNm"].Unit);
        var report = SemanticCompatibilityEvaluator.Evaluate(profile, registry.GetDriverMapping("native.inline-power-meter", "1.0.0")!, incompatible);
        Assert.False(report.Compatible, string.Join("; ", report.Errors));
        var replacement = DeviceReplacementPlanner.Analyze(
            SampleBundle(),
            "METER_A",
            "NATIVE-PM-01",
            registry,
            (driverId, version) => driverId == "native.inline-power-meter" ? incompatible : Resolve(driverId, version));

        Assert.False(replacement.CanApply, string.Join("; ", replacement.Errors) + " | " + string.Join("; ", replacement.Warnings));
        Assert.Contains(replacement.Errors, error => error.Contains("unit mismatch", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Replacement_MissingSemanticProfileIsBlocked()
    {
        var bundle = SampleBundle();
        bundle = bundle with
        {
            Aliases = bundle.AliasBindings.Select(alias => alias.Alias == "METER_A"
                ? alias with { SemanticProfile = null }
                : alias).ToArray()
        };
        var replacement = DeviceReplacementPlanner.Analyze(
            bundle,
            "METER_A",
            "NATIVE-PM-01",
            CreateRegistry(),
            Resolve);

        Assert.False(replacement.CanApply);
        Assert.Contains(replacement.Errors, error => error.Contains("no SemanticProfile", StringComparison.Ordinal));
    }

    [Fact]
    public void PrivateAction_IsNotMarkedAsStandardReplaceable()
    {
        var registry = CreateRegistry();
        var profile = registry.GetProfile(SemanticProfileCatalog.PowerMeterProfileId, SemanticProfileCatalog.ProfileVersion)!;
        var mapping = registry.GetDriverMapping("native.inline-power-meter", "1.0.0")! with { PrivateActions = ["native.only"] };
        var native = Resolve("native.inline-power-meter", "1.0.0")!;
        var contract = native with
        {
            Actions = native.Actions.Concat([
                new ActionDescriptor(
                    "native.only",
                    "Native private extension",
                    new ValueSchema(SchemaType.Object, Properties: new Dictionary<string, ValueSchema>()),
                    new ValueSchema(SchemaType.Object, Properties: new Dictionary<string, ValueSchema>()),
                    ActionSideEffect.ReadOnly)
            ]).ToArray()
        };

        var report = SemanticCompatibilityEvaluator.Evaluate(profile, mapping, contract);

        Assert.True(report.Compatible, string.Join("; ", report.Errors));
        Assert.Contains("native.only", report.PrivateExtensions);
        Assert.Contains(report.Warnings, warning => warning.Contains("not a standard replaceable capability", StringComparison.Ordinal));
    }

    [Fact]
    public void Replacement_UnknownProfileVersionIsBlocked()
    {
        var bundle = SampleBundle();
        bundle = bundle with
        {
            Aliases = bundle.AliasBindings.Select(alias => alias.Alias == "METER_A"
                ? alias with { SemanticProfile = "optical.power-meter@0.2" }
                : alias).ToArray()
        };
        var replacement = DeviceReplacementPlanner.Analyze(
            bundle,
            "METER_A",
            "NATIVE-PM-01",
            CreateRegistry(),
            Resolve);

        Assert.False(replacement.CanApply);
        Assert.Contains(replacement.Errors, error => error.Contains("was not found", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Publish_IncompatibleSemanticMappingIsBlocked()
    {
        var registry = CreateRegistry();
        var native = Resolve("native.inline-power-meter", "1.0.0")!;
        var incompatible = WithWavelengthUnit(native, "um");
        var root = Path.Combine(Path.GetTempPath(), "semantic-store-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new StationBundleFileStore(root, registry);
            var bundle = SampleBundle() with
            {
                Aliases = SampleBundle().AliasBindings.Select(alias => alias.Alias == "METER_A"
                    ? alias with { DeviceInstanceId = "NATIVE-PM-01" }
                    : alias).ToArray()
            };

            await Assert.ThrowsAsync<StationBundleCompatibilityException>(() => store.PublishAsync(
                bundle,
                (driverId, version) => driverId == "native.inline-power-meter" ? incompatible : Resolve(driverId, version),
                "tester"));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static DriverCapabilityDocument WithWavelengthUnit(DriverCapabilityDocument contract, string unit) => contract with
    {
        Actions = contract.Actions.Select(action => action.Id == "wavelength.set"
            ? action with
            {
                Input = action.Input with
                {
                    Properties = action.Input.Properties!.ToDictionary(
                        pair => pair.Key,
                        pair => pair.Key == "wavelengthNm" ? pair.Value with { Unit = unit } : pair.Value)
                }
            }
            : action).ToArray()
    };

    private static SemanticProfileRegistry CreateRegistry() => SemanticProfileCatalog.CreateDefault(Resolve);

    private static DriverCapabilityDocument? Resolve(string driverId, string version)
    {
        var catalog = new DriverPackageCatalog();
        catalog.Scan(Path.Combine(AppContext.BaseDirectory, "Packages"));
        return catalog.GetRequired(driverId, version).Contract.Capabilities;
    }

    private static StationBundle SampleBundle()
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
            "1.0.0",
            "Semantic Replacement",
            [
                new DriverPackageLock("simulator.power-meter", "1.0.0", "0.1", new string('a', 64)),
                new DriverPackageLock("native.inline-power-meter", "1.0.0", "0.1", new string('b', 64)),
                new DriverPackageLock("simulator.laser-source", "1.0.0", "0.1", new string('c', 64))
            ],
            [
                new StationInstanceDefinition("PM-01", "simulator.power-meter", "1.0.0"),
                new StationInstanceDefinition("NATIVE-PM-01", "native.inline-power-meter", "1.0.0"),
                new StationInstanceDefinition("TLS-01", "simulator.laser-source", "1.0.0")
            ],
            [flow],
            [
                new Station.Flow.Contracts.DeviceAliasBinding("METER_A", "PM-01", SemanticProfile: "optical.power-meter@0.1"),
                new Station.Flow.Contracts.DeviceAliasBinding("LASER_A", "TLS-01", SemanticProfile: "optical.laser-source@0.1")
            ],
            [new StationTagDefinition("PM-01.Power", "power.reading")],
            [new AlarmRuleDefinition("PowerHigh", "PM-01.Power", AlarmRuleKind.Threshold, AlarmRuleComparator.Above, High: -15)],
            [new RecipeDefinition(
                "default",
                "1.0.0",
                new Dictionary<string, ValueSchema> { ["wavelengthNm"] = new(SchemaType.Number, Unit: "nm") },
                new Dictionary<string, JsonElement?> { ["wavelengthNm"] = JsonSerializer.SerializeToElement(1550) })],
            [new ViewDefinition("main", "flow", "Main")],
            [new SecretReference("udl-token", "Environment", "UDL_TOKEN")]);
    }

    private sealed class RealFixture : IAsyncDisposable
    {
        private RealFixture(
            FlowRuntime runtime,
            DeviceInstanceRegistry instances,
            IDriverEndpoint nativeEndpoint,
            DeviceInstance nativeInstance,
            IReadOnlyList<DriverHostSupervisor> supervisors)
        {
            Runtime = runtime;
            Instances = instances;
            NativeEndpoint = nativeEndpoint;
            NativeInstance = nativeInstance;
            Supervisors = supervisors;
        }

        public FlowRuntime Runtime { get; }
        public DeviceInstanceRegistry Instances { get; }
        public IDriverEndpoint NativeEndpoint { get; }
        public DeviceInstance NativeInstance { get; }
        public IReadOnlyList<DriverHostSupervisor> Supervisors { get; }

        public static async Task<RealFixture> StartAsync()
        {
            var catalog = new DriverPackageCatalog();
            catalog.Scan(Path.Combine(AppContext.BaseDirectory, "Packages"));
            var instances = new DeviceInstanceRegistry(catalog);
            instances.Register(new DeviceInstanceDefinition("PM-01", "simulator.power-meter", "1.0.0"));
            var nativeInstance = instances.Register(new DeviceInstanceDefinition("NATIVE-PM-01", "native.inline-power-meter", "1.0.0"));
            instances.Register(new DeviceInstanceDefinition("TLS-01", "simulator.laser-source", "1.0.0"));
            var endpoints = new Dictionary<string, IDriverEndpoint>(StringComparer.OrdinalIgnoreCase);
            var supervisors = new List<DriverHostSupervisor>();
            foreach (var driverId in new[] { "simulator.power-meter", "native.inline-power-meter" })
            {
                var package = catalog.GetRequired(driverId, "1.0.0");
                var supervisor = new DriverHostSupervisor(CreateStartInfo(package));
                supervisors.Add(supervisor);
                endpoints[driverId] = await supervisor.StartAsync();
            }

            endpoints["simulator.laser-source"] = new EmptyEndpoint();
            var runtime = new FlowRuntime(
                new GenericInvoker(instances, new ResourceScheduler(), new InMemoryControlOperationAuditor()),
                device => endpoints[device.DriverId]);
            return new RealFixture(runtime, instances, endpoints["native.inline-power-meter"], nativeInstance, supervisors);
        }

        public ExecutionPlan Compile(StationBundle bundle) => new FlowCompiler().Compile(
            bundle,
            bundle.Flows[0].FlowId,
            bundle.Flows[0].Version,
            Resolve);

        public async ValueTask DisposeAsync()
        {
            foreach (var supervisor in Supervisors)
            {
                await supervisor.StopAsync();
            }
        }

        private static DriverHostStartInfo CreateStartInfo(DriverPackageInfo package)
        {
            var pipeName = "semantic-replacement-" + Guid.NewGuid().ToString("N");
            return new DriverHostStartInfo(
                Path.Combine(AppContext.BaseDirectory, package.Contract.Manifest.EntryPoint + ".exe"),
                $"--pipe \"{pipeName}\" --manifest \"{package.ManifestPath}\"",
                pipeName,
                package.DriverId,
                package.DriverVersion,
                AppContext.BaseDirectory,
                package.ContractVersion,
                StartupTimeout: TimeSpan.FromSeconds(5),
                ConnectionTimeout: TimeSpan.FromMilliseconds(300),
                HeartbeatInterval: TimeSpan.FromMilliseconds(500));
        }
    }

    private sealed class EmptyEndpoint : IDriverEndpoint
    {
        public Task<DriverLifecycleResult> ConnectAsync(DeviceInstance instance, CancellationToken cancellationToken) =>
            Task.FromResult(DriverLifecycleResult.Connected());
        public Task<DriverLifecycleResult> DisconnectAsync(DeviceInstance instance, CancellationToken cancellationToken) =>
            Task.FromResult(DriverLifecycleResult.Disconnected());
        public Task<DriverHealthSnapshot> GetHealthAsync(DeviceInstance instance, CancellationToken cancellationToken) =>
            Task.FromResult(new DriverHealthSnapshot(DeviceInstanceState.Online, true, "ok", DateTimeOffset.UtcNow));
        public Task<InvocationResult> InvokeAsync(InvokeRequest request, DeviceInstance instance, CancellationToken cancellationToken) =>
            Task.FromResult(InvocationResult.Succeeded(request.RequestId, JsonSerializer.SerializeToElement(new { }), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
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
