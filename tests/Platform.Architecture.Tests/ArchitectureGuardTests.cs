using System.Xml.Linq;

namespace Platform.Architecture.Tests;

public sealed class ArchitectureGuardTests
{
    private static readonly string RepoRoot = ArchitectureRules.FindRepositoryRoot();

    [Fact]
    public void GuardRules_DetectForbiddenReferences()
    {
        Assert.NotEmpty(ArchitectureRules.FindForbiddenReferences(
            "Device.Plugin.Runtime",
            ["..\\Device.Client\\Device.Client.csproj"]));
        Assert.NotEmpty(ArchitectureRules.FindForbiddenReferences(
            "Station.Flow.Runtime",
            ["..\\Device.DriverHost\\Device.DriverHost.csproj"]));
        Assert.NotEmpty(ArchitectureRules.FindForbiddenReferences(
            "Device.Plugin.Contracts",
            ["..\\Station.Workflow\\Station.Workflow.csproj"]));
        Assert.NotEmpty(ArchitectureRules.FindForbiddenReferences(
            "Device.DriverHost",
            ["..\\Station.App\\Station.App.csproj"]));
        Assert.NotEmpty(ArchitectureRules.FindForbiddenReferences(
            "Device.Driver.Sdk",
            ["..\\Device.Plugin.Runtime\\Device.Plugin.Runtime.csproj"]));
    }

    [Fact]
    public void GuardRules_DetectLegacyAdapterDeclarations()
    {
        const string source = "namespace Device.Adapters.Legacy; public sealed class LegacyDriverEndpoint { }";
        Assert.True(ArchitectureRules.ContainsLegacyAdapterDeclaration(source));
    }

    [Fact]
    public void PluginAndFlowProjects_DoNotReferenceForbiddenProjects()
    {
        var violations = new List<string>();
        foreach (var projectPath in Directory.EnumerateFiles(Path.Combine(RepoRoot, "src"), "*.csproj", SearchOption.AllDirectories))
        {
            var projectName = Path.GetFileNameWithoutExtension(projectPath);
            var references = XDocument.Load(projectPath)
                .Descendants("ProjectReference")
                .Select(element => element.Attribute("Include")?.Value)
                .Where(value => value is not null)
                .Cast<string>();

            violations.AddRange(ArchitectureRules.FindForbiddenReferences(projectName, references));
        }

        Assert.Empty(violations);
    }

    [Fact]
    public void ProductionSource_DoesNotDeclareLegacyDriverAdapter()
    {
        var violations = Directory.EnumerateFiles(Path.Combine(RepoRoot, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => ArchitectureRules.ContainsLegacyAdapterDeclaration(File.ReadAllText(path)))
            .Select(path => Path.GetRelativePath(RepoRoot, path))
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void MigrationBaseline_CoversAllExistingDriverFamilies()
    {
        var baseline = File.ReadAllText(Path.Combine(
            RepoRoot,
            "docs",
            "verification",
            "migration-baseline.md"));

        Assert.Contains("SimulatedPowerMeter", baseline);
        Assert.Contains("SimulatedLaserSource", baseline);
        Assert.Contains("SimulatedOpticalSwitch", baseline);
        Assert.Contains("CustomInlinePowerMeter", baseline);
        Assert.Contains("UdlComPowerMeter", baseline);
        Assert.Contains("UdlComLaserSource", baseline);
        Assert.Contains("UdlComOpticalSwitch", baseline);
    }

    [Fact]
    public void TargetArchitecture_DoesNotRetainLegacyRegressionGuard()
    {
        var architecture = File.ReadAllText(Path.Combine(
            RepoRoot,
            "docs",
            "architecture",
            "架构设计.md"));

        Assert.DoesNotContain("旧能力是否仍通过 Legacy Adapter 正常回归", architecture);
    }
}
