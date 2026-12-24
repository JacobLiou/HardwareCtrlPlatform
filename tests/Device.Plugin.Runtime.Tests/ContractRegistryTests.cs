using System.Text.Json;
using Device.Plugin.Contracts;

namespace Device.Plugin.Runtime.Tests;

public sealed class ContractRegistryTests
{
    [Fact]
    public void Loader_DiscoversPowerMeterActionsAndProperties()
    {
        var contract = DriverContractLoader.Load(SamplePath("simulator-driver.manifest.json"));

        Assert.Equal("simulator.power-meter", contract.Manifest.DriverId);
        Assert.Equal("power.read", contract.GetAction("POWER.READ").Id);
        Assert.Equal("power.reading", contract.GetProperty("power.reading").Id);
        Assert.Empty(contract.Capabilities.Events);
    }

    [Fact]
    public void Registry_AllowsMultipleVersionsButRejectsDuplicateVersion()
    {
        var original = LoadPowerMeter();
        var registry = new ContractRegistry();
        registry.Register(original.Manifest, original.Capabilities);

        var version2Manifest = original.Manifest with { DriverVersion = "2.0.0" };
        var version2Capabilities = original.Capabilities with { DriverVersion = "2.0.0" };
        registry.Register(version2Manifest, version2Capabilities);

        Assert.Equal(2, registry.Count);
        Assert.Equal("2.0.0", registry.GetRequired("SIMULATOR.POWER-METER", "2.0.0").Manifest.DriverVersion);

        var exception = Assert.Throws<ContractValidationException>(() =>
            registry.Register(original.Manifest, original.Capabilities));
        Assert.Contains(exception.Errors, error => error.Contains("already registered"));
    }

    [Fact]
    public void VersionAndIdentityErrors_AreAggregated()
    {
        var contract = LoadPowerMeter();
        var manifest = contract.Manifest with { ContractVersion = "0.2", DriverVersion = "2.0.0" };
        var capabilities = contract.Capabilities with { ContractVersion = "0.2", DriverVersion = "3.0.0" };

        var exception = Assert.Throws<ContractValidationException>(() =>
            DriverContractValidator.ValidateAndThrow(manifest, capabilities));

        Assert.True(exception.Errors.Count >= 3);
        Assert.Contains(exception.Errors, error => error.Contains("unsupported contract version"));
        Assert.Contains(exception.Errors, error => error.Contains("driverVersion must match"));
    }

    [Fact]
    public void DuplicateActionIds_AreRejected()
    {
        var contract = LoadPowerMeter();
        var action = contract.Capabilities.Actions[0];
        var invalid = contract.Capabilities with { Actions = [action, action] };

        var exception = Assert.Throws<ContractValidationException>(() =>
            DriverContractValidator.ValidateAndThrow(contract.Manifest, invalid));

        Assert.Contains(exception.Errors, error => error.Contains("duplicate ActionId"));
    }

    [Fact]
    public void RequiredSchemaReference_MustExistInProperties()
    {
        var contract = LoadPowerMeter();
        var action = contract.Capabilities.Actions[0];
        var invalidAction = action with { Input = action.Input with { Required = ["missing"] } };
        var invalid = contract.Capabilities with
        {
            Actions = [invalidAction, contract.Capabilities.Actions[1]]
        };

        var exception = Assert.Throws<ContractValidationException>(() =>
            DriverContractValidator.ValidateAndThrow(contract.Manifest, invalid));

        Assert.Contains(exception.Errors, error => error.Contains("not declared in properties"));
    }

    [Fact]
    public void InvalidConnectionDefault_IsRejectedDuringValidation()
    {
        var contract = LoadPowerMeter();
        var parameter = new ConnectionParameterDescriptor(
            "wavelengthNm",
            "Wavelength",
            new ValueSchema(SchemaType.Number, Minimum: 0, ExclusiveMinimum: true),
            DefaultValue: Parse("0"));
        var invalid = contract.Capabilities with { Connection = new ConnectionDescriptor([parameter]) };

        var exception = Assert.Throws<ContractValidationException>(() =>
            DriverContractValidator.ValidateAndThrow(contract.Manifest, invalid));

        Assert.Contains(exception.Errors, error => error.Contains("defaultValue") && error.Contains("> 0"));
    }

    [Fact]
    public void ValueValidator_EnforcesRequiredUnknownTypeAndRangeRules()
    {
        var schema = LoadPowerMeter().Capabilities.Actions[0].Input;

        Assert.Empty(ValueSchemaValidator.ValidateValue(Parse("{\"channel\":0}"), schema));
        AssertHasError(ValueSchemaValidator.ValidateValue(Parse("{}"), schema), "required property 'channel' is missing");
        AssertHasError(ValueSchemaValidator.ValidateValue(Parse("{\"channel\":0,\"extra\":1}"), schema), "unknown property 'extra'");
        AssertHasError(ValueSchemaValidator.ValidateValue(Parse("{\"channel\":\"zero\"}"), schema), "expected integer");
        AssertHasError(ValueSchemaValidator.ValidateValue(Parse("{\"channel\":-1}"), schema), ">= 0");
    }

    [Fact]
    public void ValueValidator_EnforcesEnumAndNullableRules()
    {
        var output = LoadPowerMeter().Capabilities.Actions[0].Output;
        var unit = output.Properties!["unit"];
        var wavelength = output.Properties["wavelengthNm"];

        Assert.Empty(ValueSchemaValidator.ValidateValue(Parse("\"dBm\""), unit));
        AssertHasError(ValueSchemaValidator.ValidateValue(Parse("\"V\""), unit), "enumValues");
        Assert.Empty(ValueSchemaValidator.ValidateValue(null, wavelength));
        AssertHasError(ValueSchemaValidator.ValidateValue(null, unit), "null is not allowed");
    }

    [Fact]
    public void ValueValidator_EnforcesArrayItemsAndCount()
    {
        var schema = new ValueSchema(
            SchemaType.Array,
            Items: new ValueSchema(SchemaType.Integer, Minimum: 1),
            MinItems: 1,
            MaxItems: 2);

        Assert.Empty(ValueSchemaValidator.ValidateValue(Parse("[1,2]"), schema));
        AssertHasError(ValueSchemaValidator.ValidateValue(Parse("[0]"), schema), ">= 1");
        AssertHasError(ValueSchemaValidator.ValidateValue(Parse("[1,2,3]"), schema), "<= 2");
        AssertHasError(ValueSchemaValidator.ValidateValue(Parse("{}"), schema), "expected array");
    }

    [Fact]
    public void PropertyBinding_MustReferenceDeclaredActionAndSchemaPath()
    {
        var contract = LoadPowerMeter();
        var property = contract.Capabilities.Properties[0];
        var invalidProperty = property with
        {
            Read = new PropertyActionBinding("missing.action", ValuePath: "missingOutput")
        };
        var invalid = contract.Capabilities with
        {
            Properties = [invalidProperty, contract.Capabilities.Properties[1]]
        };

        var exception = Assert.Throws<ContractValidationException>(() =>
            DriverContractValidator.ValidateAndThrow(contract.Manifest, invalid));

        Assert.Contains(exception.Errors, error => error.Contains("missing.action"));
    }

    [Fact]
    public void Loader_RejectsCapabilityPathEscapingPackage()
    {
        var manifest = LoadPowerMeter().Manifest with { CapabilitiesFile = "../outside.json" };
        var directory = Path.Combine(Path.GetTempPath(), "HardwareCtrl-ContractTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var manifestPath = Path.Combine(directory, "manifest.json");

        try
        {
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest, PluginJson.Options));
            var exception = Assert.Throws<ContractValidationException>(() => DriverContractLoader.Load(manifestPath));
            Assert.Contains(exception.Errors, error => error.Contains("escapes the package directory"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Registry_UnknownAction_ReturnsDiagnosticError()
    {
        var contract = LoadPowerMeter();
        var exception = Assert.Throws<KeyNotFoundException>(() => contract.GetAction("missing.action"));
        Assert.Contains("missing.action", exception.Message);
        Assert.Contains("simulator.power-meter", exception.Message);
    }

    private static void AssertHasError(IReadOnlyList<string> errors, string expected) =>
        Assert.Contains(errors, error => error.Contains(expected, StringComparison.Ordinal));

    private static DriverContract LoadPowerMeter() => DriverContractLoader.Load(SamplePath("simulator-driver.manifest.json"));

    private static string SamplePath(string fileName) =>
        Path.Combine(AppContext.BaseDirectory, "Samples", fileName);

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();
}
