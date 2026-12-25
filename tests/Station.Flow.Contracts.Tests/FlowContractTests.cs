using System.Text.Json;
using System.Xml.Linq;
using Device.Plugin.Contracts;
using Station.Flow.Contracts;

namespace Station.Flow.Contracts.Tests;

public sealed class FlowContractTests
{
    [Fact]
    public void Bundle_RoundTripAndValidation_Succeeds()
    {
        var bundle = SampleBundle();
        Assert.Empty(FlowContractValidator.ValidateBundle(bundle));

        var json = JsonSerializer.Serialize(bundle, FlowJson.Options);
        var restored = JsonSerializer.Deserialize<StationBundle>(json, FlowJson.Options)!;

        Assert.Empty(FlowContractValidator.ValidateBundle(restored));
        Assert.Equal("0.1", restored.SchemaVersion);
        Assert.Equal(5, restored.Flows[0].Nodes.Count);
        Assert.Contains("\"schemaVersion\": \"0.1\"", json);
    }

    [Fact]
    public void Alias_Rewire_DoesNotChangeFlowStructure()
    {
        var bundle = SampleBundle();
        var originalFlow = JsonSerializer.Serialize(bundle.Flows, FlowJson.Options);
        var rewired = bundle with
        {
            Instances = bundle.Instances.Concat([
                new StationInstanceDefinition("PM-02", "simulator.power-meter", "1.0.0")
            ]).ToArray(),
            Aliases = [new DeviceAliasBinding("METER_A", "PM-02"), new DeviceAliasBinding("LASER_A", "TLS-01")]
        };

        Assert.Empty(FlowContractValidator.ValidateBundle(rewired));
        Assert.Equal(originalFlow, JsonSerializer.Serialize(rewired.Flows, FlowJson.Options));
    }

    [Fact]
    public void Validator_RejectsCycle()
    {
        var bundle = SampleBundle();
        var flow = bundle.Flows[0] with
        {
            Nodes = bundle.Flows[0].Nodes.Select(node => node.NodeId == "read"
                ? node with { NextNodeId = "read" }
                : node).ToArray()
        };

        Assert.Contains(FlowContractValidator.ValidateFlow(flow, bundle), error => error.Contains("cycle", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validator_RejectsUnknownDependencyAndUnreachableNode()
    {
        var bundle = SampleBundle();
        var flow = bundle.Flows[0] with
        {
            Nodes = bundle.Flows[0].Nodes.Concat([
                new FlowNode("orphan", FlowNodeKind.End)
            ]).Select(node => node.NodeId == "read"
                ? node with { DependsOn = ["missing"] }
                : node).ToArray()
        };

        var errors = FlowContractValidator.ValidateFlow(flow, bundle);
        Assert.Contains(errors, error => error.Contains("missing dependency", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("unreachable", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validator_RejectsUnknownAlias()
    {
        var bundle = SampleBundle();
        var flow = bundle.Flows[0] with
        {
            Nodes = bundle.Flows[0].Nodes.Select(node => node.NodeId == "read"
                ? node with { DeviceAlias = "UNKNOWN" }
                : node).ToArray()
        };

        Assert.Contains(FlowContractValidator.ValidateFlow(flow, bundle), error => error.Contains("unknown Alias", StringComparison.Ordinal));
    }

    [Fact]
    public void Validator_RejectsPlaintextSecret()
    {
        var bundle = SampleBundle() with
        {
            Instances = [new StationInstanceDefinition(
                "PM-01",
                "simulator.power-meter",
                "1.0.0",
                ConnectionValues: new Dictionary<string, JsonElement?>
                {
                    ["token"] = JsonSerializer.SerializeToElement("plaintext")
                },
                SecretParameters: ["token"]),
                new StationInstanceDefinition("TLS-01", "simulator.laser-source", "1.0.0")
            ]
        };

        Assert.Contains(FlowContractValidator.ValidateBundle(bundle), error => error.Contains("plaintext secret", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validator_RejectsInvalidDriverLockAndRootEscape()
    {
        var bundle = SampleBundle() with
        {
            PackageRoot = "../drivers",
            DriverPackages = [new DriverPackageLock("simulator.power-meter", "1.0.0", "0.1", "bad")]
        };

        var errors = FlowContractValidator.ValidateBundle(bundle);
        Assert.Contains(errors, error => error.Contains("PackageRoot", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("ManifestSha256", StringComparison.Ordinal));
    }

    [Fact]
    public void Validator_RejectsSelfSubFlow()
    {
        var bundle = SampleBundle();
        var selfSubFlow = bundle.Flows[0] with
        {
            Nodes = bundle.Flows[0].Nodes.Select(node => node.NodeId == "read"
                ? node with
                {
                    Kind = FlowNodeKind.SubFlow,
                    FlowId = bundle.Flows[0].FlowId,
                    FlowVersion = bundle.Flows[0].Version
                }
                : node).ToArray()
        };

        var errors = FlowContractValidator.ValidateFlow(selfSubFlow, bundle);
        Assert.Contains(errors, error => error.Contains("own Flow", StringComparison.Ordinal));
    }

    [Fact]
    public void Validator_RejectsUnknownRecipeAndSecretBinding()
    {
        var bundle = SampleBundle();
        var flow = bundle.Flows[0] with
        {
            Nodes = bundle.Flows[0].Nodes.Select(node => node.NodeId == "set"
                ? node with
                {
                    InputBindings =
                    [
                        new FlowBinding("wavelengthNm", FlowBindingSource.Recipe, SourcePath: "missing"),
                        new FlowBinding("token", FlowBindingSource.SecretRef, SourcePath: "unknown")
                    ]
                }
                : node).ToArray()
        };

        var errors = FlowContractValidator.ValidateFlow(flow, bundle);
        Assert.Contains(errors, error => error.Contains("unknown parameter", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("unknown SecretRef", StringComparison.Ordinal));
    }

    [Fact]
    public void ConditionNode_IsAcceptedWithoutArbitraryScript()
    {
        var bundle = SampleBundle();
        var flow = new FlowDefinition(
            "condition-flow",
            "1.0.0",
            "start",
            [
                new FlowNode("start", FlowNodeKind.Start, NextNodeId: "check"),
                new FlowNode(
                    "check",
                    FlowNodeKind.Condition,
                    Condition: new FlowCondition(
                        FlowConditionOperator.IsTrue,
                        new FlowBinding("enabled", FlowBindingSource.Literal, Value: JsonSerializer.SerializeToElement(true))),
                    TrueNextNodeId: "end",
                    FalseNextNodeId: "end"),
                new FlowNode("end", FlowNodeKind.End)
            ]);

        Assert.Empty(FlowContractValidator.ValidateFlow(flow, bundle));
    }

    [Fact]
    public void Loader_SaveAndLoad_EnforcesValidation()
    {
        var path = Path.Combine(Path.GetTempPath(), "station-bundle-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var bundle = SampleBundle();
            FlowContractLoader.SaveBundle(path, bundle);
            var restored = FlowContractLoader.LoadBundle(path);
            Assert.Equal(bundle.StationId, restored.StationId);

            var invalid = bundle with { PackageRoot = "../escape" };
            Assert.Throws<FlowContractValidationException>(() => FlowContractLoader.SaveBundle(path, invalid));
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void PublishedExample_LoadsAsValidBundle()
    {
        var path = Path.Combine(FindRepositoryRoot(), "docs", "spec", "examples", "station-bundle-minimal.json");
        var bundle = FlowContractLoader.LoadBundle(path);
        Assert.Equal("ST-01", bundle.StationId);
        Assert.Equal(2, bundle.AliasBindings.Count);
        Assert.Contains(bundle.Flows[0].Nodes, node => node.Kind == FlowNodeKind.Data);
        Assert.True(File.Exists(Path.Combine(FindRepositoryRoot(), "docs", "spec", "schemas", "station-bundle-v0.1.schema.json")));
    }

    [Fact]
    public void ContractsProject_HasNoDriverOrWpfDependencies()
    {
        var projectPath = Path.Combine(FindRepositoryRoot(), "src", "Station.Flow.Contracts", "Station.Flow.Contracts.csproj");
        var references = XDocument.Load(projectPath)
            .Descendants("ProjectReference")
            .Select(element => Path.GetFileNameWithoutExtension(element.Attribute("Include")!.Value))
            .ToArray();

        Assert.Single(references);
        Assert.Equal("Device.Plugin.Contracts", references[0]);
        Assert.DoesNotContain("Device.DriverHost", references);
        Assert.DoesNotContain("Station.App", references);
        Assert.DoesNotContain("Station.Shell", references);
    }

    private static StationBundle SampleBundle()
    {
        var nodes = new[]
        {
            new FlowNode("start", FlowNodeKind.Start, NextNodeId: "read"),
            new FlowNode(
                "read",
                FlowNodeKind.Action,
                DeviceAlias: "METER_A",
                ActionId: "power.read",
                InputBindings: [Literal("channel", 0)],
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
                InputBindings: [Literal("enabled", true)],
                DependsOn: ["set"],
                NextNodeId: "end"),
            new FlowNode("end", FlowNodeKind.End)
        };
        var flow = new FlowDefinition("station-power", "1.0.0", "start", nodes);
        return new StationBundle(
            "ST-01",
            "1.0.0",
            "Station Test",
            [
                new DriverPackageLock("simulator.power-meter", "1.0.0", "0.1", new string('a', 64)),
                new DriverPackageLock("simulator.laser-source", "1.0.0", "0.1", new string('b', 64))
            ],
            [
                new StationInstanceDefinition("PM-01", "simulator.power-meter", "1.0.0"),
                new StationInstanceDefinition("TLS-01", "simulator.laser-source", "1.0.0")
            ],
            [flow],
            [new DeviceAliasBinding("METER_A", "PM-01"), new DeviceAliasBinding("LASER_A", "TLS-01")],
            [new StationTagDefinition("PM-01.Power", "power.reading")],
            [new AlarmRuleDefinition("PowerHigh", "PM-01.Power", AlarmRuleKind.Threshold, AlarmRuleComparator.Above, High: -15)],
            [new RecipeDefinition(
                "default",
                "1.0.0",
                new Dictionary<string, ValueSchema> { ["wavelengthNm"] = new(SchemaType.Number) },
                new Dictionary<string, JsonElement?> { ["wavelengthNm"] = JsonSerializer.SerializeToElement(1550) })],
            [new ViewDefinition("main", "flow", "Main")],
            [new SecretReference("udl-token", "Environment", "UDL_TOKEN")]);
    }

    private static FlowBinding Literal(string target, object value) =>
        new(target, FlowBindingSource.Literal, Value: JsonSerializer.SerializeToElement(value));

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
