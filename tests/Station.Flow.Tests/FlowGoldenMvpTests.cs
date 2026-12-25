using System.Text.Json;
using Device.Contracts.Tags;
using Device.DriverHost;
using Device.Integration.Plugin;
using Device.Plugin.Contracts;
using Device.Plugin.Runtime;
using Device.Tags;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Station.Alarms;
using Station.Flow.Contracts;
using Station.Session;
using Station.Workflow;

namespace Station.Flow.Tests;

public sealed class FlowGoldenMvpTests
{
    [Fact]
    public async Task GoldenFlow_CompletedAlarmRejectedShelvedAndUploaded()
    {
        await using var fixture = await RealFixture.StartAsync();
        var root = TempDirectory();
        try
        {
            var options = Options.Create(new SessionOptions
            {
                StationId = "ST-01",
                OperatorId = "tester",
                RecipeName = "default",
                RecipeVersion = "1.0.0",
                RootDirectory = Path.Combine(root, "sessions")
            });
            var store = new JsonSessionStore(options);
            var tags = new InMemoryTagStore();
            var alarms = new AlarmEngine(tags, new[]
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
            var workflow = new FlowStationWorkflow(
                fixture.Runtime,
                fixture.Plan,
                interlocks: [new NoActiveAlarmsInterlock(alarms)]);
            var recorder = FlowSessionRecordFactory.CreateRecorder(workflow, store, options, fixture.Plan);

            await workflow.StartAsync();
            await recorder.LastSave!;

            var firstPending = await store.ListPendingAsync();
            var first = Assert.Single(firstPending);
            var firstRecord = await store.TryGetAsync(first.SessionId);
            Assert.NotNull(firstRecord);
            Assert.Equal("Completed", firstRecord.Result);
            Assert.Equal("station-power", firstRecord.Context!["flow.id"]);
            Assert.Equal(fixture.Plan.PlanHash, firstRecord.Context["flow.planHash"]);
            Assert.Equal(5, firstRecord.Steps.Count);
            var read = firstRecord.Steps.Single(step => step.NodeId == "read");
            Assert.Equal("power.read", read.ActionId);
            Assert.Equal("simulator.power-meter", read.DriverId);
            Assert.Equal("1.0.0", read.DriverVersion);
            Assert.False(string.IsNullOrWhiteSpace(read.RequestId));
            Assert.Contains("channel", read.InputText);

            var bridge = new GenericTagBridge(
                new PluginTagBridgeOptions(
                    [new PluginTagDefinition("PM-01.Power", "power.reading", TagAccess.Read, 50, 500, 1000, "dBm", true, "value")],
                    []),
                tags);
            bridge.Attach(fixture.PowerInstance, fixture.Invoker, fixture.PowerEndpoint);
            await bridge.StartAsync();
            try
            {
                await WaitUntilAsync(() => alarms.ActiveAlarms.Any(alarm => alarm.AlarmId == "PowerHigh"), TimeSpan.FromSeconds(5));
                await Assert.ThrowsAsync<WorkflowStartRejectedException>(() => workflow.StartAsync());

                Assert.True(alarms.TryShelve("PowerHigh", TimeSpan.FromMinutes(1)));
                await workflow.StartAsync();
                await recorder.LastSave!;
            }
            finally
            {
                await bridge.StopAsync();
            }

            Assert.Equal(2, (await store.ListPendingAsync()).Count);
            var uploadOptions = Options.Create(new SessionUploadOptions
            {
                Enabled = false,
                DestinationDirectory = Path.Combine(root, "uploads")
            });
            var dispatcher = new SessionUploadDispatcher(
                store,
                new FileUploadGateway(uploadOptions),
                uploadOptions,
                NullLogger<SessionUploadDispatcher>.Instance);
            var uploaded = await dispatcher.UploadPendingAsync();

            Assert.Equal(2, uploaded);
            Assert.Empty(await store.ListPendingAsync());
            Assert.Equal(2, Directory.GetFiles(Path.Combine(root, "uploads"), "*.json").Length);
            var history = await store.ListAsync(new SessionHistoryQuery());
            Assert.Equal(2, history.Count);
            Assert.All(history, item => Assert.Equal(SessionFileState.Uploaded, item.FileState));
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public async Task GoldenFlow_AbortedProducesOneAbortedSession()
    {
        await using var fixture = await RealFixture.StartAsync();
        var root = TempDirectory();
        try
        {
            var flow = new FlowDefinition(
                "abort-flow",
                "1.0.0",
                "start",
                [
                    new FlowNode("start", FlowNodeKind.Start, NextNodeId: "wait"),
                    new FlowNode("wait", FlowNodeKind.Wait, DurationMs: 500, NextNodeId: "end"),
                    new FlowNode("end", FlowNodeKind.End)
                ]);
            var plan = fixture.Compile(SampleBundle() with { Flows = [flow] });
            var workflow = new FlowStationWorkflow(fixture.Runtime, plan);
            var options = Options.Create(new SessionOptions { RootDirectory = Path.Combine(root, "sessions") });
            var store = new JsonSessionStore(options);
            var recorder = FlowSessionRecordFactory.CreateRecorder(workflow, store, options, plan);

            var run = workflow.StartAsync();
            await Task.Delay(30);
            await workflow.AbortAsync();
            await run;
            await recorder.LastSave!;

            var pending = Assert.Single(await store.ListPendingAsync());
            var record = await store.TryGetAsync(pending.SessionId);
            Assert.Equal("Aborted", record!.Result);
            Assert.Equal(FlowNodeStatus.Cancelled.ToString(), record.Steps.Single(step => step.NodeId == "wait").Status);
            Assert.Equal(FlowNodeStatus.Skipped.ToString(), record.Steps.Single(step => step.NodeId == "end").Status);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public async Task GoldenFlow_FaultedProducesOneFaultedSessionAndReset()
    {
        await using var fixture = await RealFixture.StartAsync(("SIMULATOR_CORRUPT_POWER_READING", "true"));
        var root = TempDirectory();
        try
        {
            var workflow = new FlowStationWorkflow(fixture.Runtime, fixture.Plan);
            var options = Options.Create(new SessionOptions { RootDirectory = Path.Combine(root, "sessions") });
            var store = new JsonSessionStore(options);
            var recorder = FlowSessionRecordFactory.CreateRecorder(workflow, store, options, fixture.Plan);

            await workflow.StartAsync();
            await recorder.LastSave!;

            var pending = Assert.Single(await store.ListPendingAsync());
            var record = await store.TryGetAsync(pending.SessionId);
            Assert.Equal("Faulted", record!.Result);
            Assert.Equal(WorkstationState.Fault, workflow.State);
            await workflow.ResetAsync();
            Assert.Equal(WorkstationState.Idle, workflow.State);
        }
        finally
        {
            DeleteDirectory(root);
        }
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
            "Golden MVP",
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
                new Dictionary<string, JsonElement?> { ["wavelengthNm"] = JsonSerializer.SerializeToElement(1550) })],
            [new ViewDefinition("main", "flow", "Main")],
            [new SecretReference("udl-token", "Environment", "UDL_TOKEN")]);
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

    private static string TempDirectory() => Path.Combine(Path.GetTempPath(), "flow-mvp-" + Guid.NewGuid().ToString("N"));

    private static void DeleteDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private sealed class RealFixture : IAsyncDisposable
    {
        private RealFixture(
            FlowRuntime runtime,
            ExecutionPlan plan,
            DeviceInstanceRegistry instances,
            GenericInvoker invoker,
            DeviceInstance powerInstance,
            IDriverEndpoint powerEndpoint,
            IReadOnlyList<DriverHostSupervisor> supervisors)
        {
            Runtime = runtime;
            Plan = plan;
            Instances = instances;
            Invoker = invoker;
            PowerInstance = powerInstance;
            PowerEndpoint = powerEndpoint;
            Supervisors = supervisors;
        }

        public FlowRuntime Runtime { get; }
        public ExecutionPlan Plan { get; }
        public DeviceInstanceRegistry Instances { get; }
        public GenericInvoker Invoker { get; }
        public DeviceInstance PowerInstance { get; }
        public IDriverEndpoint PowerEndpoint { get; }
        public IReadOnlyList<DriverHostSupervisor> Supervisors { get; }

        public static async Task<RealFixture> StartAsync((string Name, string Value)? environment = null)
        {
            var catalog = new DriverPackageCatalog();
            catalog.Scan(Path.Combine(AppContext.BaseDirectory, "Packages"));
            var instances = new DeviceInstanceRegistry(catalog);
            var power = instances.Register(new DeviceInstanceDefinition("PM-01", "simulator.power-meter", "1.0.0"));
            instances.Register(new DeviceInstanceDefinition("TLS-01", "simulator.laser-source", "1.0.0"));
            var endpoints = new Dictionary<string, IDriverEndpoint>(StringComparer.OrdinalIgnoreCase);
            var supervisors = new List<DriverHostSupervisor>();
            foreach (var driverId in new[] { "simulator.power-meter", "simulator.laser-source" })
            {
                var package = catalog.GetRequired(driverId, "1.0.0");
                var supervisor = new DriverHostSupervisor(CreateStartInfo(package, environment));
                supervisors.Add(supervisor);
                endpoints[driverId] = await supervisor.StartAsync();
            }

            var invoker = new GenericInvoker(instances, new ResourceScheduler(), new InMemoryControlOperationAuditor());
            var runtime = new FlowRuntime(invoker, device => endpoints[device.DriverId]);
            var plan = new FlowCompiler().Compile(
                SampleBundle(),
                "station-power",
                "1.0.0",
                (driverId, version) => catalog.GetRequired(driverId, version).Contract.Capabilities);
            return new RealFixture(runtime, plan, instances, invoker, power, endpoints["simulator.power-meter"], supervisors);
        }

        public ExecutionPlan Compile(StationBundle bundle) => new FlowCompiler().Compile(
            bundle,
            bundle.Flows[0].FlowId,
            bundle.Flows[0].Version,
            (driverId, version) => Catalog.GetRequired(driverId, version).Contract.Capabilities);

        private DriverPackageCatalog Catalog
        {
            get
            {
                var catalog = new DriverPackageCatalog();
                catalog.Scan(Path.Combine(AppContext.BaseDirectory, "Packages"));
                return catalog;
            }
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var supervisor in Supervisors)
            {
                await supervisor.StopAsync();
            }
        }

        private static DriverHostStartInfo CreateStartInfo(
            DriverPackageInfo package,
            (string Name, string Value)? environment)
        {
            var pipeName = "flow-mvp-" + Guid.NewGuid().ToString("N");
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
                HeartbeatInterval: TimeSpan.FromMilliseconds(500),
                Environment: environment is null
                    ? new Dictionary<string, string>()
                    : new Dictionary<string, string> { [environment.Value.Name] = environment.Value.Value });
        }
    }
}
