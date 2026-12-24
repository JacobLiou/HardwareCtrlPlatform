using System.Text.Json;
using Device.Plugin.Contracts;

namespace Device.Plugin.Runtime.Tests;

public sealed class PackageInstanceCatalogTests
{
    [Fact]
    public void PackageCatalog_DiscoversAndLocksDriverVersionAndDescriptorHash()
    {
        var catalog = new DriverPackageCatalog();
        catalog.Scan(SampleDirectory());

        var package = catalog.GetRequired("simulator.power-meter", "1.0.0");
        Assert.Equal(1, catalog.Count);
        Assert.Equal(1, catalog.Contracts.Count);
        Assert.Equal("1.0.0", package.DriverVersion);
        Assert.Equal(64, package.DescriptorSha256.Length);
        Assert.Equal("power.read", package.Contract.GetAction("power.read").Id);

        var hash = package.DescriptorSha256;
        catalog.Scan(SampleDirectory());
        Assert.Equal(hash, catalog.GetRequired("simulator.power-meter", "1.0.0").DescriptorSha256);
    }

    [Fact]
    public void PackageCatalog_DuplicateVersionAcrossDirectories_IsRejectedAtomically()
    {
        using var temp = new TempDirectory();
        var source = LoadPowerMeter();
        WritePackage(Path.Combine(temp.Path, "a"), source.Manifest, source.Capabilities);
        WritePackage(Path.Combine(temp.Path, "b"), source.Manifest, source.Capabilities);
        var catalog = new DriverPackageCatalog();

        var exception = Assert.Throws<ContractValidationException>(() => catalog.Scan(temp.Path));

        Assert.Contains(exception.Errors, error => error.Contains("Duplicate driver package"));
        Assert.Equal(0, catalog.Count);
        Assert.Equal(0, catalog.Contracts.Count);
    }

    [Fact]
    public void PackageCatalog_IgnoresManifestCopiesUnderBuildOutputDirectories()
    {
        using var temp = new TempDirectory();
        var source = LoadPowerMeter();
        WritePackage(temp.Path, source.Manifest, source.Capabilities);
        WritePackage(Path.Combine(temp.Path, "bin", "Debug"), source.Manifest, source.Capabilities);
        WritePackage(Path.Combine(temp.Path, "obj", "Debug"), source.Manifest, source.Capabilities);
        var catalog = new DriverPackageCatalog();

        catalog.Scan(temp.Path);

        Assert.Equal(1, catalog.Count);
    }

    [Fact]
    public void PackageCatalog_PackageRootUnderBuildOutput_IsNotExcluded()
    {
        using var temp = new TempDirectory();
        var source = LoadPowerMeter();
        var packageRoot = Path.Combine(temp.Path, "bin", "Debug", "package");
        WritePackage(packageRoot, source.Manifest, source.Capabilities);
        var catalog = new DriverPackageCatalog();

        catalog.Scan(packageRoot);

        Assert.Equal(1, catalog.Count);
    }

    [Fact]
    public void PackageCatalog_InvalidManifestAfterValidPackage_DoesNotPartiallyCommit()
    {
        using var temp = new TempDirectory();
        var source = LoadPowerMeter();
        WritePackage(Path.Combine(temp.Path, "a-valid"), source.Manifest, source.Capabilities);
        File.WriteAllText(Path.Combine(temp.Path, "z-invalid.manifest.json"), "{ invalid json");
        var catalog = new DriverPackageCatalog();

        Assert.Throws<ContractValidationException>(() => catalog.Scan(temp.Path));

        Assert.Equal(0, catalog.Count);
        Assert.Equal(0, catalog.Contracts.Count);
    }

    [Fact]
    public void InstanceRegistry_RegistersAndRebindsAliasWithoutChangingAlias()
    {
        var registry = CreateDefaultRegistry();
        registry.Register(new DeviceInstanceDefinition("PM-01", "simulator.power-meter", "1.0.0"));
        registry.Register(new DeviceInstanceDefinition("PM-02", "simulator.power-meter", "1.0.0"));

        registry.BindAlias("PrimaryMeter", "PM-01");
        Assert.Equal("PM-01", registry.GetRequiredByAlias("PrimaryMeter").Definition.InstanceId);

        registry.BindAlias("PrimaryMeter", "PM-02");
        Assert.Equal("PM-02", registry.GetRequiredByAlias("PrimaryMeter").Definition.InstanceId);
        Assert.Single(registry.AliasBindings());
        Assert.True(registry.UnbindAlias("PrimaryMeter"));
        Assert.Throws<KeyNotFoundException>(() => registry.GetRequiredByAlias("PrimaryMeter"));
    }

    [Fact]
    public void InstanceRegistry_DuplicateInstanceAndUnknownPackage_AreRejected()
    {
        var registry = CreateDefaultRegistry();
        registry.Register(new DeviceInstanceDefinition("PM-01", "simulator.power-meter", "1.0.0"));

        Assert.Throws<ContractValidationException>(() =>
            registry.Register(new DeviceInstanceDefinition("PM-01", "simulator.power-meter", "1.0.0")));

        var exception = Assert.Throws<ContractValidationException>(() =>
            registry.Register(new DeviceInstanceDefinition("PM-02", "missing.driver", "1.0.0")));
        Assert.Contains(exception.Errors, error => error.Contains("Driver package not found"));
    }

    [Fact]
    public void InstanceRegistry_UnknownConnectionParameter_IsRejected()
    {
        var registry = CreateDefaultRegistry();
        var definition = new DeviceInstanceDefinition(
            "PM-01",
            "simulator.power-meter",
            "1.0.0",
            new Dictionary<string, JsonElement?> { ["unknown"] = Parse("1") });

        var exception = Assert.Throws<ContractValidationException>(() => registry.Register(definition));
        Assert.Contains(exception.Errors, error => error.Contains("Unknown connection parameter 'unknown'"));
    }

    [Fact]
    public void InstanceRegistry_SecretMustUseSecretRefAndSnapshotRedactsIt()
    {
        using var temp = new TempDirectory();
        var registry = CreateSecretRegistry(temp.Path);
        var plainText = new DeviceInstanceDefinition(
            "PM-01",
            "simulator.power-meter",
            "1.0.0",
            new Dictionary<string, JsonElement?> { ["password"] = Parse("\"plain\"") });

        var exception = Assert.Throws<ContractValidationException>(() => registry.Register(plainText));
        Assert.Contains(exception.Errors, error => error.Contains("must use SecretRef"));

        var valid = new DeviceInstanceDefinition(
            "PM-01",
            "simulator.power-meter",
            "1.0.0",
            new Dictionary<string, JsonElement?> { ["channel"] = Parse("1") },
            new Dictionary<string, string> { ["password"] = "secret://pm/password" },
            "SHARED-PM");
        registry.Register(valid);

        var snapshot = Assert.Single(registry.Snapshots());
        Assert.Equal("SHARED-PM", snapshot.ResourceKey);
        var json = JsonSerializer.Serialize(snapshot);
        Assert.DoesNotContain("password", json);
        Assert.DoesNotContain("secret://", json);
        Assert.Contains("channel", json);
    }

    [Fact]
    public void InstanceRegistry_NonSecretValueIsSchemaValidated()
    {
        using var temp = new TempDirectory();
        var registry = CreateSecretRegistry(temp.Path);
        var definition = new DeviceInstanceDefinition(
            "PM-01",
            "simulator.power-meter",
            "1.0.0",
            new Dictionary<string, JsonElement?> { ["channel"] = Parse("-1") },
            new Dictionary<string, string> { ["password"] = "secret://pm/password" });

        var exception = Assert.Throws<ContractValidationException>(() => registry.Register(definition));
        Assert.Contains(exception.Errors, error => error.Contains("connection.channel") && error.Contains(">= 0"));
    }

    [Fact]
    public void InstanceRegistry_SecretRefOnNonSecretParameter_IsRejected()
    {
        using var temp = new TempDirectory();
        var registry = CreateSecretRegistry(temp.Path);
        var definition = new DeviceInstanceDefinition(
            "PM-01",
            "simulator.power-meter",
            "1.0.0",
            SecretReferences: new Dictionary<string, string>
            {
                ["password"] = "secret://pm/password",
                ["channel"] = "secret://pm/channel"
            });

        var exception = Assert.Throws<ContractValidationException>(() => registry.Register(definition));
        Assert.Contains(exception.Errors, error => error.Contains("not secret") && error.Contains("channel"));
    }

    private DeviceInstanceRegistry CreateDefaultRegistry()
    {
        var catalog = new DriverPackageCatalog();
        catalog.Scan(SampleDirectory());
        return new DeviceInstanceRegistry(catalog);
    }

    private DeviceInstanceRegistry CreateSecretRegistry(string root)
    {
        var source = LoadPowerMeter();
        var parameters = new[]
        {
            new ConnectionParameterDescriptor(
                "password",
                "Password",
                new ValueSchema(SchemaType.String, MinLength: 1),
                Required: true,
                Secret: true),
            new ConnectionParameterDescriptor(
                "channel",
                "Channel",
                new ValueSchema(SchemaType.Integer, Minimum: 0),
                Required: true)
        };
        var capabilities = source.Capabilities with { Connection = new ConnectionDescriptor(parameters) };
        WritePackage(root, source.Manifest, capabilities);
        var catalog = new DriverPackageCatalog();
        catalog.Scan(root);
        return new DeviceInstanceRegistry(catalog);
    }

    private static DriverContract LoadPowerMeter() =>
        DriverContractLoader.Load(Path.Combine(SampleDirectory(), "simulator-driver.manifest.json"));

    private static void WritePackage(
        string directory,
        DriverPackageManifest manifest,
        DriverCapabilityDocument capabilities)
    {
        Directory.CreateDirectory(directory);
        var packageManifest = manifest with { CapabilitiesFile = "capabilities.json" };
        File.WriteAllText(
            Path.Combine(directory, "driver.manifest.json"),
            JsonSerializer.Serialize(packageManifest, PluginJson.Options));
        File.WriteAllText(
            Path.Combine(directory, "capabilities.json"),
            JsonSerializer.Serialize(capabilities, PluginJson.Options));
    }

    private static string SampleDirectory() => Path.Combine(AppContext.BaseDirectory, "Samples");

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "HardwareCtrl-PackageTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }
}
