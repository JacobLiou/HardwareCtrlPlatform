using System.Text.Json;
using System.Xml.Linq;
using Device.Plugin.Contracts;
using Device.Plugin.Runtime;
using Station.Flow.Contracts;

namespace Station.Flow.Tests;

public sealed class FlowCompilerTests
{
    [Fact]
    public void Compile_ResolvesAliasesAndProducesStablePlanHash()
    {
        var bundle = SampleBundle();
        var first = Compile(bundle);
        var second = Compile(bundle);

        Assert.Equal(new[] { "start", "read", "set", "laser", "end" }, first.Nodes.Select(node => node.NodeId));
        Assert.Equal("simulator.power-meter", first.Nodes.Single(node => node.NodeId == "read").Device!.DriverId);
        Assert.Equal("simulator.laser-source", first.Nodes.Single(node => node.NodeId == "laser").Device!.DriverId);
        Assert.Equal(64, first.PlanHash.Length);
        Assert.Equal(first.PlanHash, second.PlanHash);
        Assert.NotNull(first.Nodes.Single(node => node.NodeId == "read").Action);
    }

    [Fact]
    public void CompileAll_ReturnsIndependentPlanForEachFlow()
    {
        var bundle = SampleBundle();
        var secondFlow = bundle.Flows[0] with { FlowId = "second-flow" };
        var multiFlow = bundle with { Flows = [bundle.Flows[0], secondFlow] };

        var plans = new FlowCompiler().CompileAll(multiFlow, Resolver());

        Assert.Equal(2, plans.Count);
        Assert.Equal(new[] { "station-power", "second-flow" }, plans.Select(plan => plan.FlowId));
        Assert.NotEqual(plans[0].PlanHash, plans[1].PlanHash);
    }

    [Fact]
    public void Compile_DoesNotMutateSourceBundle()
    {
        var bundle = SampleBundle();
        var before = JsonSerializer.Serialize(bundle, FlowJson.Options);
        _ = Compile(bundle);
        Assert.Equal(before, JsonSerializer.Serialize(bundle, FlowJson.Options));
    }

    [Fact]
    public void Compiler_RejectsUnknownAction()
    {
        var bundle = ReplaceNode(node => node.NodeId == "read" ? node with { ActionId = "power.missing" } : node);
        var errors = CompileErrors(bundle);
        Assert.Contains(errors, error => error.Contains("was not found", StringComparison.Ordinal));
    }

    [Fact]
    public void Compiler_RejectsMissingRequiredArgument()
    {
        var bundle = ReplaceNode(node => node.NodeId == "read" ? node with { InputBindings = [] } : node);
        var errors = CompileErrors(bundle);
        Assert.Contains(errors, error => error.Contains("required Action input 'channel'", StringComparison.Ordinal));
    }

    [Fact]
    public void Compiler_RejectsInvalidLiteral()
    {
        var bundle = ReplaceNode(node => node.NodeId == "read"
            ? node with { InputBindings = [Literal("channel", -1)] }
            : node);
        var errors = CompileErrors(bundle);
        Assert.Contains(errors, error => error.Contains(">= 0", StringComparison.Ordinal));
    }

    [Fact]
    public void Compiler_RejectsSchemaMismatchWithoutConversion()
    {
        var bundle = ReplaceNode(node => node.NodeId == "set"
            ? node with { InputBindings = [Literal("wavelengthNm", "1550")] }
            : node);
        var errors = CompileErrors(bundle);
        Assert.Contains(errors, error => error.Contains("explicit", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Compiler_AllowsExplicitNumericConversion()
    {
        var bundle = ReplaceNode(node => node.NodeId == "set"
            ? node with { InputBindings = [Literal("wavelengthNm", "1550", FlowBindingConversion.ToNumber)] }
            : node);
        var plan = Compile(bundle);
        var binding = plan.Nodes.Single(node => node.NodeId == "set").InputBindings.Single();
        Assert.Equal(FlowBindingConversion.ToNumber, binding.Conversion);
    }

    [Fact]
    public void Compiler_RejectsUnitMismatch()
    {
        var bundle = SampleBundle() with
        {
            Recipes =
            [
                new RecipeDefinition(
                    "default",
                    "1.0.0",
                    new Dictionary<string, ValueSchema> { ["wavelengthNm"] = new(SchemaType.Number, Unit: "um") })
            ]
        };
        var errors = CompileErrors(bundle);
        Assert.Contains(errors, error => error.Contains("incompatible units", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Compiler_RejectsInvalidOutputBinding()
    {
        var bundle = ReplaceNode(node => node.NodeId == "read"
            ? node with { OutputBindings = new Dictionary<string, string> { ["missing"] = "powerValue" } }
            : node);
        var errors = CompileErrors(bundle);
        Assert.Contains(errors, error => error.Contains("output binding", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Compiler_RejectsParallelResourceConflict()
    {
        var flow = new FlowDefinition(
            "parallel-conflict",
            "1.0.0",
            "start",
            [
                new FlowNode("start", FlowNodeKind.Start, NextNodeId: "check"),
                new FlowNode(
                    "check",
                    FlowNodeKind.Condition,
                    Condition: new FlowCondition(
                        FlowConditionOperator.IsTrue,
                        Literal("enabled", true)),
                    TrueNextNodeId: "readA",
                    FalseNextNodeId: "readB"),
                ActionNode("readA", "join"),
                ActionNode("readB", "join"),
                new FlowNode("join", FlowNodeKind.Parallel, DependsOn: ["readA", "readB"], NextNodeId: "end"),
                new FlowNode("end", FlowNodeKind.End)
            ]);
        var bundle = SampleBundle() with { Flows = [flow] };
        var errors = CompileErrors(bundle, flow.FlowId, flow.Version);
        Assert.Contains(errors, error => error.Contains("parallel conflict", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Compiler_PlanDoesNotContainSecretValues()
    {
        var bundle = SampleBundle() with
        {
            Instances =
            [
                new StationInstanceDefinition(
                    "PM-01",
                    "simulator.power-meter",
                    "1.0.0",
                    SecretReferences: new Dictionary<string, string> { ["token"] = "secret-value" }),
                new StationInstanceDefinition("TLS-01", "simulator.laser-source", "1.0.0")
            ]
        };
        var plan = Compile(bundle);
        var json = JsonSerializer.Serialize(plan, FlowJson.Options);
        Assert.DoesNotContain("secret-value", json);
    }

    [Fact]
    public void Compiler_RejectsMissingDriverContract()
    {
        var bundle = SampleBundle();
        var errors = Assert.Throws<FlowCompileException>(() => new FlowCompiler().Compile(
            bundle,
            "station-power",
            "1.0.0",
            (_, _) => null)).Errors;
        Assert.Contains(errors, error => error.Contains("was not found", StringComparison.Ordinal));
    }

    [Fact]
    public void CompilerProject_HasAllowedReferences()
    {
        var projectPath = Path.Combine(FindRepositoryRoot(), "src", "Station.Flow", "Station.Flow.csproj");
        var references = XDocument.Load(projectPath)
            .Descendants("ProjectReference")
            .Select(element => Path.GetFileNameWithoutExtension(element.Attribute("Include")!.Value))
            .ToArray();

        Assert.Equal(6, references.Length);
        Assert.Contains("Device.Plugin.Contracts", references);
        Assert.Contains("Station.Flow.Contracts", references);
        Assert.Contains("Device.Plugin.Runtime", references);
        Assert.Contains("Station.Workflow", references);
        Assert.Contains("Station.Session", references);
        Assert.Contains("Station.Security", references);
        Assert.DoesNotContain("Device.DriverHost", references);
        Assert.DoesNotContain("Station.App", references);
    }

    private static ExecutionPlan Compile(StationBundle bundle) => new FlowCompiler().Compile(
        bundle,
        bundle.Flows[0].FlowId,
        bundle.Flows[0].Version,
        Resolver());

    private static IReadOnlyList<string> CompileErrors(
        StationBundle bundle,
        string? flowId = null,
        string? flowVersion = null) => Assert.Throws<FlowCompileException>(() => new FlowCompiler().Compile(
            bundle,
            flowId ?? bundle.Flows[0].FlowId,
            flowVersion ?? bundle.Flows[0].Version,
            Resolver())).Errors;

    private static StationBundle ReplaceNode(Func<FlowNode, FlowNode> replace)
    {
        var bundle = SampleBundle();
        return bundle with
        {
            Flows = [bundle.Flows[0] with { Nodes = bundle.Flows[0].Nodes.Select(replace).ToArray() }]
        };
    }

    private static Func<string, string, DriverCapabilityDocument?> Resolver()
    {
        var catalog = new DriverPackageCatalog();
        catalog.Scan(Path.Combine(AppContext.BaseDirectory, "Packages"));
        return (driverId, version) => catalog.GetRequired(driverId, version).Contract.Capabilities;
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
            "Compiler Test",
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

    private static FlowNode ActionNode(string nodeId, string? nextNodeId = null) => new(
        nodeId,
        FlowNodeKind.Action,
        DeviceAlias: "METER_A",
        ActionId: "power.read",
        InputBindings: [Literal("channel", 0)],
        OutputBindings: new Dictionary<string, string> { ["value"] = "powerValue" },
        NextNodeId: nextNodeId);

    private static FlowBinding Literal(string target, object value, FlowBindingConversion conversion = FlowBindingConversion.None) =>
        new(target, FlowBindingSource.Literal, Value: JsonSerializer.SerializeToElement(value), Conversion: conversion);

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
}
