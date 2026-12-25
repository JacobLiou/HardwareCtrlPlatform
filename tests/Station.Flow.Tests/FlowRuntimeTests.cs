using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Device.DriverHost;
using Device.Plugin.Contracts;
using Device.Plugin.Runtime;
using Station.Flow.Contracts;
using Station.Workflow;

namespace Station.Flow.Tests;

public sealed class FlowRuntimeTests
{
    [Fact]
    public async Task RealDrivers_CrossDriverFlow_CompletesWithNodeTrace()
    {
        await using var fixture = await RealFixture.StartAsync();
        var workflow = new FlowStationWorkflow(fixture.Runtime, fixture.Plan);

        await workflow.StartAsync();

        Assert.Equal(WorkstationState.Idle, workflow.State);
        Assert.Equal(FlowRunStatus.Succeeded, workflow.LastResult!.Status);
        var read = workflow.LastResult.Trace.Nodes.Single(node => node.NodeId == "read");
        var laser = workflow.LastResult.Trace.Nodes.Single(node => node.NodeId == "laser");
        Assert.Equal(FlowNodeStatus.Succeeded, read.Status);
        Assert.Equal(FlowNodeStatus.Succeeded, laser.Status);
        Assert.Equal("PM-01", read.DeviceInstanceId);
        Assert.Equal("TLS-01", laser.DeviceInstanceId);
        Assert.False(string.IsNullOrWhiteSpace(read.RequestId));
        Assert.Contains("channel", read.InputText);
        Assert.Contains("-10", read.OutputText);
    }

    [Fact]
    public async Task RealDrivers_InvalidOutput_FaultsAndResetReturnsIdle()
    {
        await using var fixture = await RealFixture.StartAsync(("SIMULATOR_CORRUPT_POWER_READING", "true"));
        var workflow = new FlowStationWorkflow(fixture.Runtime, fixture.Plan);

        await workflow.StartAsync();

        Assert.Equal(WorkstationState.Fault, workflow.State);
        Assert.Equal(FlowRunStatus.Failed, workflow.LastResult!.Status);
        Assert.Equal("DriverError", workflow.LastResult.Trace.Nodes.Single(node => node.NodeId == "read").ErrorCode);
        await workflow.ResetAsync();
        Assert.Equal(WorkstationState.Idle, workflow.State);
    }

    [Fact]
    public async Task Runtime_InvalidOutputIsRejected()
    {
        var fixture = FakeFixture.Create();
        fixture.Endpoint.InvalidOutputAlways = true;
        var plan = fixture.Compile(SampleBundle());
        var workflow = new FlowStationWorkflow(fixture.Runtime, plan);

        await workflow.StartAsync();

        Assert.Equal(WorkstationState.Fault, workflow.State);
        Assert.Equal("InvalidOutput", workflow.LastResult!.Trace.Nodes.Single(node => node.NodeId == "read").ErrorCode);
    }

    [Fact]
    public async Task Runtime_DataNodeAndCondition_SelectOnlyTheTrueBranch()
    {
        var fixture = FakeFixture.Create();
        var flow = new FlowDefinition(
            "data-condition",
            "1.0.0",
            "start",
            [
                new FlowNode("start", FlowNodeKind.Start, NextNodeId: "read"),
                ActionNode("read", "data"),
                new FlowNode(
                    "data",
                    FlowNodeKind.Data,
                    Operation: FlowDataOperation.Select,
                    InputBindings: [new FlowBinding("value", FlowBindingSource.NodeOutput, SourceNodeId: "read", SourcePath: "value")],
                    OutputBindings: new Dictionary<string, string> { ["selected"] = "powerValue" },
                    NextNodeId: "check"),
                new FlowNode(
                    "check",
                    FlowNodeKind.Condition,
                    Condition: new FlowCondition(FlowConditionOperator.IsTrue, Literal("enabled", true)),
                    TrueNextNodeId: "end",
                    FalseNextNodeId: "laser"),
                new FlowNode(
                    "laser",
                    FlowNodeKind.Action,
                    DeviceAlias: "LASER_A",
                    ActionId: "output.set",
                    InputBindings: [Literal("enabled", true)],
                    NextNodeId: "end"),
                new FlowNode("end", FlowNodeKind.End)
            ]);
        var plan = fixture.Compile(SampleBundle() with { Flows = [flow] });
        var result = await fixture.Runtime.RunAsync(plan, FlowRunContext.ForPlan(plan));

        Assert.Equal(FlowRunStatus.Succeeded, result.Status);
        Assert.Equal(-10, result.Variables["powerValue"]!.Value.GetDouble());
        Assert.Equal(FlowNodeStatus.Succeeded, result.Trace.Nodes.Single(node => node.NodeId == "data").Status);
        Assert.Equal(FlowNodeStatus.Skipped, result.Trace.Nodes.Single(node => node.NodeId == "laser").Status);
    }

    [Fact]
    public async Task Workflow_WaitAbort_ReturnsIdleAndSkipsEnd()
    {
        var fixture = FakeFixture.Create();
        var flow = new FlowDefinition(
            "wait-flow",
            "1.0.0",
            "start",
            [
                new FlowNode("start", FlowNodeKind.Start, NextNodeId: "wait"),
                new FlowNode("wait", FlowNodeKind.Wait, DurationMs: 500, NextNodeId: "end"),
                new FlowNode("end", FlowNodeKind.End)
            ]);
        var plan = fixture.Compile(SampleBundle() with { Flows = [flow] });
        var workflow = new FlowStationWorkflow(fixture.Runtime, plan);

        var run = workflow.StartAsync();
        await Task.Delay(30);
        await workflow.AbortAsync();
        await run;

        Assert.Equal(WorkstationState.Idle, workflow.State);
        Assert.Equal(FlowRunStatus.Cancelled, workflow.LastResult!.Status);
        Assert.Equal(FlowNodeStatus.Cancelled, workflow.LastResult.Trace.Nodes.Single(node => node.NodeId == "wait").Status);
        Assert.Equal(FlowNodeStatus.Skipped, workflow.LastResult.Trace.Nodes.Single(node => node.NodeId == "end").Status);
    }

    [Fact]
    public async Task Runtime_InvalidInput_FailsBeforeInvocation()
    {
        var fixture = FakeFixture.Create();
        var plan = fixture.Compile(SampleBundle());
        var nodes = plan.Nodes.Select(node => node.NodeId == "read"
            ? node with { InputBindings = [ResolvedLiteral("channel", -1)] }
            : node).ToArray();
        plan = plan with { Nodes = nodes };
        var workflow = new FlowStationWorkflow(fixture.Runtime, plan);

        await workflow.StartAsync();

        Assert.Equal(WorkstationState.Fault, workflow.State);
        Assert.Empty(fixture.Endpoint.Requests);
        Assert.Equal("InvalidArgument", workflow.LastResult!.Trace.Nodes.Single(node => node.NodeId == "read").ErrorCode);
    }

    [Fact]
    public async Task Runtime_ParallelJoinWithoutSplitIsAccepted()
    {
        var fixture = FakeFixture.Create();
        var flow = new FlowDefinition(
            "parallel-flow",
            "1.0.0",
            "start",
            [
                new FlowNode("start", FlowNodeKind.Start, NextNodeId: "check"),
                new FlowNode(
                    "check",
                    FlowNodeKind.Condition,
                    Condition: new FlowCondition(FlowConditionOperator.IsTrue, Literal("enabled", true)),
                    TrueNextNodeId: "readA",
                    FalseNextNodeId: "readB"),
                ActionNode("readA", "join", resourceKey: "A"),
                ActionNode("readB", "join", resourceKey: "B"),
                new FlowNode("join", FlowNodeKind.Parallel, DependsOn: ["readA", "readB"], NextNodeId: "end"),
                new FlowNode("end", FlowNodeKind.End)
            ]);
        var plan = fixture.Compile(SampleBundle() with { Flows = [flow] });
        var workflow = new FlowStationWorkflow(fixture.Runtime, plan);

        await workflow.StartAsync();

        Assert.Equal(WorkstationState.Idle, workflow.State);
        Assert.Equal(FlowRunStatus.Succeeded, workflow.LastResult!.Status);
        Assert.Equal(FlowNodeStatus.Succeeded, workflow.LastResult.Trace.Nodes.Single(node => node.NodeId == "join").Status);
        Assert.Equal(FlowNodeStatus.Succeeded, workflow.LastResult.Trace.Nodes.Single(node => node.NodeId == "readA").Status);
        Assert.Equal(FlowNodeStatus.Skipped, workflow.LastResult.Trace.Nodes.Single(node => node.NodeId == "readB").Status);
    }

    [Fact]
    public async Task WorkflowStepRunner_RetriesCertainFailureWithinBound()
    {
        var fixture = FakeFixture.Create();
        fixture.Endpoint.FailFirst = 1;
        var plan = fixture.Compile(SampleBundle());
        plan = plan with
        {
            Nodes = plan.Nodes.Select(node => node.NodeId == "read"
                ? node with { Action = node.Action! with { RetrySafety = RetrySafety.Allowed } }
                : node).ToArray()
        };
        var workflow = new FlowStationWorkflow(fixture.Runtime, plan);

        await workflow.StartAsync();

        Assert.True(workflow.State == WorkstationState.Idle, workflow.LastResult?.Error);
        Assert.Equal(2, fixture.Endpoint.Requests.Count(request => request.ActionId == "power.read"));
        Assert.Equal(FlowRunStatus.Succeeded, workflow.LastResult!.Status);
    }

    [Fact]
    public async Task WorkflowStepRunner_DoesNotRetryIndeterminateResult()
    {
        var fixture = FakeFixture.Create();
        fixture.Endpoint.IndeterminateAlways = true;
        var plan = fixture.Compile(SampleBundle());
        plan = plan with
        {
            Nodes = plan.Nodes.Select(node => node.NodeId == "read"
                ? node with { Action = node.Action! with { RetrySafety = RetrySafety.Allowed } }
                : node).ToArray()
        };
        var workflow = new FlowStationWorkflow(fixture.Runtime, plan);

        await workflow.StartAsync();

        Assert.Equal(WorkstationState.Fault, workflow.State);
        Assert.Single(fixture.Endpoint.Requests);
        Assert.Equal(CompletionCertainty.Unknown, workflow.LastResult!.Trace.Nodes.Single(node => node.NodeId == "read").Completion);
    }

    [Fact]
    public async Task WorkflowStepRunner_TimeoutFaultsWithoutRetry()
    {
        var fixture = FakeFixture.Create();
        fixture.Endpoint.DelayMs = 200;
        var plan = fixture.Compile(SampleBundle());
        plan = plan with
        {
            Nodes = plan.Nodes.Select(node => node.NodeId == "read"
                ? node with { TimeoutMs = 20 }
                : node).ToArray()
        };
        var workflow = new FlowStationWorkflow(fixture.Runtime, plan);

        await workflow.StartAsync();

        Assert.Equal(WorkstationState.Fault, workflow.State);
        Assert.Single(fixture.Endpoint.Requests);
        var timeoutTrace = workflow.LastResult!.Trace.Nodes.Single(node => node.NodeId == "read");
        Assert.Equal("Timeout", timeoutTrace.ErrorCode);
    }

    [Fact]
    public async Task Runtime_TraceSanitizesSecrets()
    {
        var fixture = FakeFixture.Create();
        fixture.Endpoint.FailureMessage = "token=secret-value";
        var plan = fixture.Compile(SampleBundle());
        var context = new FlowRunContext(
            plan.PlanHash,
            secrets: new Dictionary<string, string> { ["token"] = "secret-value" });

        var result = await fixture.Runtime.RunAsync(plan, context);

        Assert.Equal(FlowRunStatus.Failed, result.Status);
        Assert.Contains("***", result.Error);
        Assert.DoesNotContain("secret-value", result.Error);
        Assert.DoesNotContain("secret-value", result.Trace.Nodes.Single(node => node.NodeId == "read").ErrorMessage);
    }

    [Fact]
    public async Task Runtime_ParallelBranchesUseDifferentResourcesConcurrently()
    {
        var fixture = FakeFixture.Create();
        fixture.Endpoint.DelayMs = 50;
        var plan = fixture.Compile(SampleBundle() with { Flows = [ParallelFlow("A", "B")] });

        var result = await fixture.Runtime.RunAsync(plan, FlowRunContext.ForPlan(plan));

        Assert.Equal(FlowRunStatus.Succeeded, result.Status);
        Assert.True(fixture.Endpoint.MaxConcurrent > 1);
        Assert.All(result.Trace.Nodes.Where(node => node.NodeId is "readA" or "readB" or "join"), node => Assert.Equal(FlowNodeStatus.Succeeded, node.Status));
    }

    [Fact]
    public async Task Runtime_ParallelSameResourceUsesExplicitLock()
    {
        var fixture = FakeFixture.Create();
        fixture.Endpoint.DelayMs = 50;
        var plan = fixture.Compile(SampleBundle() with { Flows = [ParallelFlow("shared", "shared")] });

        var result = await fixture.Runtime.RunAsync(plan, FlowRunContext.ForPlan(plan));

        Assert.Equal(FlowRunStatus.Succeeded, result.Status);
        Assert.Equal(1, fixture.Endpoint.MaxConcurrent);
    }

    [Fact]
    public async Task Runtime_ParallelAbortCancelsAllBranches()
    {
        var fixture = FakeFixture.Create();
        fixture.Endpoint.DelayMs = 500;
        var plan = fixture.Compile(SampleBundle() with { Flows = [ParallelFlow("A", "B")] });
        var workflow = new FlowStationWorkflow(fixture.Runtime, plan);

        var run = workflow.StartAsync();
        await Task.Delay(30);
        await workflow.AbortAsync();
        await run;

        Assert.Equal(WorkstationState.Idle, workflow.State);
        Assert.Equal(FlowRunStatus.Cancelled, workflow.LastResult!.Status);
        Assert.All(workflow.LastResult.Trace.Nodes.Where(node => node.NodeId is "readA" or "readB"), node => Assert.Equal(FlowNodeStatus.Cancelled, node.Status));
        Assert.Equal(FlowNodeStatus.Skipped, workflow.LastResult.Trace.Nodes.Single(node => node.NodeId == "join").Status);
    }

    [Fact]
    public async Task Runtime_SubFlowMergesVersionedTraceAndOutputs()
    {
        var fixture = FakeFixture.Create();
        var parent = new FlowDefinition(
            "parent",
            "1.0.0",
            "start",
            [
                new FlowNode("start", FlowNodeKind.Start, NextNodeId: "sub"),
                new FlowNode(
                    "sub",
                    FlowNodeKind.SubFlow,
                    FlowId: "child",
                    FlowVersion: "1.0.0",
                    OutputBindings: new Dictionary<string, string> { ["powerValue"] = "childPower" },
                    NextNodeId: "end"),
                new FlowNode("end", FlowNodeKind.End)
            ]);
        var child = new FlowDefinition(
            "child",
            "1.0.0",
            "start",
            [
                new FlowNode("start", FlowNodeKind.Start, NextNodeId: "read"),
                ActionNode("read", "end"),
                new FlowNode("end", FlowNodeKind.End)
            ]);
        var plans = fixture.CompileAll(SampleBundle() with { Flows = [parent, child] });
        var runtime = fixture.CreateRuntimeWithSubPlans(plans);

        var result = await runtime.RunAsync(
            plans.Single(plan => plan.FlowId == "parent"),
            FlowRunContext.ForPlan(plans.Single(plan => plan.FlowId == "parent")));

        Assert.Equal(FlowRunStatus.Succeeded, result.Status);
        Assert.Equal(-10, result.Variables["childPower"]!.Value.GetDouble());
        Assert.Contains(result.Trace.Nodes, node => node.NodeId == "sub/read" && node.ParentNodeId == "sub");
        Assert.Equal(FlowNodeStatus.Succeeded, result.Trace.Nodes.Single(node => node.NodeId == "sub").Status);
    }

    [Fact]
    public async Task Runtime_CompensationRunsOnlyOnCertainFailure()
    {
        var fixture = FakeFixture.Create();
        fixture.Endpoint.FailureActionId = "power.read";
        fixture.Endpoint.FailureMessage = "failed";
        var plan = fixture.Compile(CompensatingBundle());
        var result = await fixture.Runtime.RunAsync(plan, FlowRunContext.ForPlan(plan));

        var trace = result.Trace.Nodes.Single(node => node.NodeId == "read");
        Assert.Equal(FlowRunStatus.Failed, result.Status);
        Assert.Equal("Succeeded", trace.CompensationStatus);
        Assert.False(string.IsNullOrWhiteSpace(trace.CompensationRequestId));
        Assert.Contains(fixture.Endpoint.Requests, request => request.ActionId == "wavelength.set");
    }

    [Fact]
    public async Task Runtime_UnknownFailureDoesNotCompensate()
    {
        var fixture = FakeFixture.Create();
        fixture.Endpoint.IndeterminateAlways = true;
        var plan = fixture.Compile(CompensatingBundle());
        var result = await fixture.Runtime.RunAsync(plan, FlowRunContext.ForPlan(plan));

        var trace = result.Trace.Nodes.Single(node => node.NodeId == "read");
        Assert.Equal("SkippedUnknown", trace.CompensationStatus);
        Assert.DoesNotContain(fixture.Endpoint.Requests, request => request.ActionId == "wavelength.set");
    }

    private static FlowDefinition ParallelFlow(string? firstResource, string? secondResource) => new(
        "parallel-branches",
        "1.0.0",
        "start",
        [
            new FlowNode("start", FlowNodeKind.Start, NextNodeId: "parallel"),
            new FlowNode("parallel", FlowNodeKind.Parallel, BranchNodeIds: ["readA", "readB"], NextNodeId: "join"),
            ActionNode("readA", resourceKey: firstResource),
            ActionNode("readB", resourceKey: secondResource),
            new FlowNode("join", FlowNodeKind.Parallel, DependsOn: ["readA", "readB"], NextNodeId: "end"),
            new FlowNode("end", FlowNodeKind.End)
        ]);

    private static StationBundle CompensatingBundle()
    {
        var bundle = SampleBundle();
        return bundle with
        {
            Flows = [bundle.Flows[0] with
            {
                Nodes = bundle.Flows[0].Nodes.Select(node => node.NodeId == "read"
                    ? node with
                    {
                        Compensation = new FlowCompensation(
                            "METER_A",
                            "wavelength.set",
                            [Literal("wavelengthNm", 1550)])
                    }
                    : node).ToArray()
            }]
        };
    }

    private static StationBundle SampleBundle()
    {
        var flow = new FlowDefinition(
            "station-power",
            "1.0.0",
            "start",
            [
                new FlowNode("start", FlowNodeKind.Start, NextNodeId: "read"),
                ActionNode("read", "set"),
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
                    InputBindings: [Literal("enabled", true)],
                    NextNodeId: "end"),
                new FlowNode("end", FlowNodeKind.End)
            ]);
        return new StationBundle(
            "ST-01",
            "1.0.0",
            "Runtime Test",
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

    private static FlowNode ActionNode(string nodeId, string? nextNodeId = null, string? resourceKey = null) => new(
        nodeId,
        FlowNodeKind.Action,
        DeviceAlias: "METER_A",
        ActionId: "power.read",
        InputBindings: [Literal("channel", 0)],
        OutputBindings: new Dictionary<string, string> { ["value"] = "powerValue" },
        NextNodeId: nextNodeId,
        ResourceKey: resourceKey);

    private static FlowBinding Literal(string target, object value) =>
        new(target, FlowBindingSource.Literal, Value: JsonSerializer.SerializeToElement(value));

    private static ResolvedBinding ResolvedLiteral(string target, object value) =>
        new(target, FlowBindingSource.Literal, null, null, JsonSerializer.SerializeToElement(value), null, true, null, null, FlowBindingConversion.None);

    private sealed class FakeFixture
    {
        private FakeFixture(
            DriverPackageCatalog catalog,
            FlowRuntime runtime,
            FakeEndpoint endpoint)
        {
            Catalog = catalog;
            Runtime = runtime;
            Endpoint = endpoint;
        }

        public DriverPackageCatalog Catalog { get; }
        public FlowRuntime Runtime { get; }
        public FakeEndpoint Endpoint { get; }

        public static FakeFixture Create()
        {
            var catalog = new DriverPackageCatalog();
            catalog.Scan(Path.Combine(AppContext.BaseDirectory, "Packages"));
            var instances = new DeviceInstanceRegistry(catalog);
            instances.Register(new DeviceInstanceDefinition("PM-01", "simulator.power-meter", "1.0.0"));
            instances.Register(new DeviceInstanceDefinition("TLS-01", "simulator.laser-source", "1.0.0"));
            var endpoint = new FakeEndpoint();
            var runtime = new FlowRuntime(
                new GenericInvoker(instances, new ResourceScheduler(), new InMemoryControlOperationAuditor()),
                _ => endpoint);
            return new FakeFixture(catalog, runtime, endpoint);
        }

        public ExecutionPlan Compile(StationBundle bundle) => new FlowCompiler().Compile(
            bundle,
            bundle.Flows[0].FlowId,
            bundle.Flows[0].Version,
            (driverId, version) => Catalog.GetRequired(driverId, version).Contract.Capabilities);

        public IReadOnlyList<ExecutionPlan> CompileAll(StationBundle bundle) => new FlowCompiler().CompileAll(
            bundle,
            (driverId, version) => Catalog.GetRequired(driverId, version).Contract.Capabilities);

        public FlowRuntime CreateRuntimeWithSubPlans(IReadOnlyList<ExecutionPlan> plans)
        {
            var instances = new DeviceInstanceRegistry(Catalog);
            instances.Register(new DeviceInstanceDefinition("PM-01", "simulator.power-meter", "1.0.0"));
            instances.Register(new DeviceInstanceDefinition("TLS-01", "simulator.laser-source", "1.0.0"));
            return new FlowRuntime(
                new GenericInvoker(instances, new ResourceScheduler(), new InMemoryControlOperationAuditor()),
                _ => Endpoint,
                (flowId, version) => plans.SingleOrDefault(plan => plan.FlowId == flowId && plan.FlowVersion == version));
        }
    }

    private sealed class RealFixture : IAsyncDisposable
    {
        private RealFixture(
            FlowRuntime runtime,
            ExecutionPlan plan,
            IReadOnlyList<DriverHostSupervisor> supervisors)
        {
            Runtime = runtime;
            Plan = plan;
            Supervisors = supervisors;
        }

        public FlowRuntime Runtime { get; }
        public ExecutionPlan Plan { get; }
        public IReadOnlyList<DriverHostSupervisor> Supervisors { get; }

        public static async Task<RealFixture> StartAsync((string Name, string Value)? environment = null)
        {
            var catalog = new DriverPackageCatalog();
            catalog.Scan(Path.Combine(AppContext.BaseDirectory, "Packages"));
            var instances = new DeviceInstanceRegistry(catalog);
            instances.Register(new DeviceInstanceDefinition("PM-01", "simulator.power-meter", "1.0.0"));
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

            var runtime = new FlowRuntime(
                new GenericInvoker(instances, new ResourceScheduler(), new InMemoryControlOperationAuditor()),
                device => endpoints[device.DriverId]);
            var plan = new FlowCompiler().Compile(
                SampleBundle(),
                "station-power",
                "1.0.0",
                (driverId, version) => catalog.GetRequired(driverId, version).Contract.Capabilities);
            return new RealFixture(runtime, plan, supervisors);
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
            var pipeName = "flow-runtime-" + Guid.NewGuid().ToString("N");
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

    private sealed class FakeEndpoint : IDriverEndpoint
    {
        public int FailFirst { get; set; }
        public bool IndeterminateAlways { get; set; }
        public bool InvalidOutputAlways { get; set; }
        public string? FailureMessage { get; set; }
        public string? FailureActionId { get; set; }
        public int DelayMs { get; set; }
        public int MaxConcurrent { get; private set; }
        public ConcurrentQueue<InvokeRequest> Requests { get; } = new();
        private int _currentConcurrent;

        public Task<DriverLifecycleResult> ConnectAsync(DeviceInstance instance, CancellationToken cancellationToken) =>
            Task.FromResult(DriverLifecycleResult.Connected());

        public Task<DriverLifecycleResult> DisconnectAsync(DeviceInstance instance, CancellationToken cancellationToken) =>
            Task.FromResult(DriverLifecycleResult.Disconnected());

        public Task<DriverHealthSnapshot> GetHealthAsync(DeviceInstance instance, CancellationToken cancellationToken) =>
            Task.FromResult(new DriverHealthSnapshot(DeviceInstanceState.Online, true, "ok", DateTimeOffset.UtcNow));

        public async Task<InvocationResult> InvokeAsync(InvokeRequest request, DeviceInstance instance, CancellationToken cancellationToken)
        {
            var concurrent = Interlocked.Increment(ref _currentConcurrent);
            MaxConcurrent = Math.Max(MaxConcurrent, concurrent);
            try
            {
                Requests.Enqueue(request);
                if (DelayMs > 0)
                {
                    await Task.Delay(DelayMs, cancellationToken);
                }

                if (FailFirst > 0)
                {
                    FailFirst--;
                    return Failed(request, InvocationErrorCode.Offline, "temporary offline");
                }

                if (IndeterminateAlways)
                {
                    return InvocationResult.Indeterminate(
                        request.RequestId,
                        new InvocationError(InvocationErrorCode.CommunicationError, "unknown"),
                        DateTimeOffset.UtcNow,
                        DateTimeOffset.UtcNow);
                }

                if (FailureMessage is not null && (FailureActionId is null || request.ActionId == FailureActionId))
                {
                    return Failed(request, InvocationErrorCode.DriverError, FailureMessage);
                }

                if (InvalidOutputAlways && request.ActionId == "power.read")
                {
                    return InvocationResult.Succeeded(
                        request.RequestId,
                        JsonSerializer.SerializeToElement(new { value = "bad", unit = "dBm", wavelengthNm = 1550.0 }),
                        DateTimeOffset.UtcNow,
                        DateTimeOffset.UtcNow);
                }

                var output = request.ActionId switch
                {
                    "power.read" => JsonSerializer.SerializeToElement(new { value = -10.0, unit = "dBm", wavelengthNm = 1550.0 }),
                    "wavelength.set" or "output.set" => JsonSerializer.SerializeToElement(new { }),
                    _ => JsonSerializer.SerializeToElement(new { })
                };
                return InvocationResult.Succeeded(request.RequestId, output, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
            }
            finally
            {
                Interlocked.Decrement(ref _currentConcurrent);
            }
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

        private static InvocationResult Failed(InvokeRequest request, InvocationErrorCode code, string message) =>
            InvocationResult.Failed(
                request.RequestId,
                new InvocationError(code, message),
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow);
    }
}
