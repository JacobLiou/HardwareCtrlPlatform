using System.Text.Json;
using Device.Plugin.Contracts;

namespace Device.Plugin.Contracts.Tests;

public sealed class PluginContractTests
{
    [Fact]
    public void Manifest_RoundTrip_PreservesPackageIdentityAndRuntime()
    {
        var manifest = Load<DriverPackageManifest>("simulator-driver.manifest.json");

        var json = JsonSerializer.Serialize(manifest, PluginJson.Options);
        var roundTrip = JsonSerializer.Deserialize<DriverPackageManifest>(json, PluginJson.Options);

        Assert.NotNull(roundTrip);
        Assert.Equal(manifest.DriverId, roundTrip.DriverId);
        Assert.Equal(manifest.DriverVersion, roundTrip.DriverVersion);
        Assert.Equal(manifest.Runtime, roundTrip.Runtime);
        Assert.Equal(manifest.Architecture, roundTrip.Architecture);
        Assert.Equal(manifest.EntryPoint, roundTrip.EntryPoint);
        Assert.Equal(manifest.CapabilitiesFile, roundTrip.CapabilitiesFile);
        Assert.Contains("\"contractVersion\": \"0.1\"", json);
    }

    [Fact]
    public void DifferentCapabilityDocuments_DeserializeWithoutDeviceSpecificContracts()
    {
        var powerMeter = Load<DriverCapabilityDocument>("simulated-power-meter.capabilities.json");
        var opticalSwitch = Load<DriverCapabilityDocument>("simulated-optical-switch.capabilities.json");

        Assert.Equal(2, powerMeter.Actions.Count);
        Assert.Single(opticalSwitch.Actions);
        Assert.Equal("power.read", powerMeter.Actions[0].Id);
        Assert.Equal("path.switch", opticalSwitch.Actions[0].Id);
        Assert.Equal(2, opticalSwitch.Actions[0].Input.Properties!.Count);
        Assert.True(powerMeter.Actions[1].Input.Properties!["wavelengthNm"].ExclusiveMinimum);
        Assert.True(opticalSwitch.Properties[0].Subscribable);
        Assert.Equal("dBm", powerMeter.Actions[0].Output.Properties!["value"].Unit);
    }

    [Fact]
    public void UnknownEnumValue_IsRejected()
    {
        var json = File.ReadAllText(SamplePath("simulated-power-meter.capabilities.json"))
            .Replace("\"sideEffect\": \"readOnly\"", "\"sideEffect\": \"notARealSideEffect\"");

        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<DriverCapabilityDocument>(json, PluginJson.Options));
    }

    [Fact]
    public void InvokeRequest_RoundTrip_PreservesArgumentsAndExecutionContext()
    {
        var runId = Guid.NewGuid();
        var request = new InvokeRequest(
            "REQ-001",
            "PM-01",
            "power.read",
            Parse("{\"channel\":0}"),
            new InvocationContext(
                InvocationCallerKind.Flow,
                "PM-RESOURCE",
                runId,
                "NODE-READ",
                "operator-a",
                "PrimaryMeter"),
            DateTimeOffset.Parse("2026-12-24T12:00:00Z"));

        var json = JsonSerializer.Serialize(request, PluginJson.Options);
        var roundTrip = JsonSerializer.Deserialize<InvokeRequest>(json, PluginJson.Options);

        Assert.NotNull(roundTrip);
        Assert.Equal(request.RequestId, roundTrip.RequestId);
        Assert.Equal(0, roundTrip.Arguments.GetProperty("channel").GetInt32());
        Assert.Equal(InvocationCallerKind.Flow, roundTrip.Context.Caller);
        Assert.Equal(runId, roundTrip.Context.RunId);
        Assert.Equal("PrimaryMeter", roundTrip.Context.DeviceAlias);
        Assert.Contains("\"caller\": \"flow\"", json);
    }

    [Fact]
    public void SuccessfulResult_HasCertainCompletion()
    {
        var result = InvocationResult.Succeeded(
            "REQ-002",
            Parse("{\"value\":-10}"),
            DateTimeOffset.Parse("2026-12-24T12:00:00Z"),
            DateTimeOffset.Parse("2026-12-24T12:00:01Z"));

        Assert.Equal(InvocationStatus.Succeeded, result.Status);
        Assert.Equal(CompletionCertainty.Certain, result.Completion);
        Assert.Null(result.Error);
        Assert.Equal(TimeSpan.FromSeconds(1), result.Duration);
    }

    [Fact]
    public void TimedOutResult_DoesNotClaimDeviceStopped()
    {
        var result = InvocationResult.TimedOut(
            "REQ-003",
            DateTimeOffset.Parse("2026-12-24T12:00:00Z"),
            DateTimeOffset.Parse("2026-12-24T12:00:01Z"));

        Assert.Equal(InvocationStatus.TimedOut, result.Status);
        Assert.Equal(CompletionCertainty.Unknown, result.Completion);
        Assert.Equal(InvocationErrorCode.Timeout, result.Error!.Code);
        Assert.Contains("completion is unknown", result.Error.Message);
    }

    [Fact]
    public void CancelledResult_RequiresConfirmedCancellation()
    {
        var result = InvocationResult.Cancelled(
            "REQ-004",
            DateTimeOffset.Parse("2026-12-24T12:00:00Z"),
            DateTimeOffset.Parse("2026-12-24T12:00:01Z"));

        Assert.Equal(InvocationStatus.Cancelled, result.Status);
        Assert.Equal(CompletionCertainty.Certain, result.Completion);
        Assert.Contains("confirmed cancellation", result.Error!.Message);
    }

    [Fact]
    public void IndeterminateResult_PreservesDriverDiagnosticSeparately()
    {
        var error = new InvocationError(
            InvocationErrorCode.CommunicationError,
            "Connection lost after dispatch.",
            "DRIVER-IO",
            "Native detail");

        var result = InvocationResult.Indeterminate(
            "REQ-005",
            error,
            DateTimeOffset.Parse("2026-12-24T12:00:00Z"),
            DateTimeOffset.Parse("2026-12-24T12:00:01Z"),
            "request was sent");

        Assert.Equal(CompletionCertainty.Unknown, result.Completion);
        Assert.Equal("DRIVER-IO", result.Error!.DriverCode);
        Assert.Equal("request was sent", result.DriverDiagnostic);
    }

    [Fact]
    public void MissingRequiredValueFields_AreRejected()
    {
        var missingSideEffect = File.ReadAllText(SamplePath("simulated-power-meter.capabilities.json"))
            .Replace("\"sideEffect\": \"readOnly\",", string.Empty);

        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<DriverCapabilityDocument>(missingSideEffect, PluginJson.Options));
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<ValueSchema>("{}", PluginJson.Options));
    }

    [Fact]
    public void JsonSchemas_AreValidJsonDocuments()
    {
        var schemaFiles = Directory.GetFiles(
            Path.Combine(AppContext.BaseDirectory, "Schemas"),
            "*.schema.json");

        Assert.True(schemaFiles.Length >= 3);
        Assert.Contains(schemaFiles, file => Path.GetFileName(file) == "station-bundle-v0.1.schema.json");
        foreach (var schemaFile in schemaFiles)
        {
            using var schema = JsonDocument.Parse(File.ReadAllText(schemaFile));
            Assert.Equal(JsonValueKind.Object, schema.RootElement.ValueKind);
            Assert.True(schema.RootElement.TryGetProperty("$schema", out _));
        }
    }

    [Fact]
    public void ContractVersion_OnlyAcceptsSupportedVersion()
    {
        Assert.True(PluginContractVersion.IsSupported("0.1"));
        Assert.False(PluginContractVersion.IsSupported("0.2"));
        Assert.False(PluginContractVersion.IsSupported(null));
    }

    private static T Load<T>(string fileName)
    {
        var value = JsonSerializer.Deserialize<T>(File.ReadAllText(SamplePath(fileName)), PluginJson.Options);
        Assert.NotNull(value);
        return value;
    }

    private static string SamplePath(string fileName) =>
        Path.Combine(AppContext.BaseDirectory, "Samples", fileName);

    private static JsonElement Parse(string json) =>
        JsonDocument.Parse(json).RootElement.Clone();
}
