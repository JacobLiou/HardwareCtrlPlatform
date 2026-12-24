using System.Text.Json;
using Device.Plugin.Contracts;

namespace Device.Plugin.Runtime.Tests;

public sealed class GenericInvokerTests
{
    [Fact]
    public async Task ValidInvocation_RunsEndpointAndWritesAudit()
    {
        var fixture = new InvokerFixture();
        var endpoint = new FakeDriverEndpoint();

        var result = await fixture.Invoker.InvokeAsync(
            Request("power.read", "{\"channel\":0}"),
            endpoint);

        Assert.Equal(InvocationStatus.Succeeded, result.Status);
        Assert.Equal(-10, result.Output!.Value.GetProperty("value").GetDouble());
        Assert.Equal(1, endpoint.InvocationCount);
        var audit = Assert.Single(fixture.Auditor.GetRecent());
        Assert.Equal(result.RequestId, audit.RequestId);
        Assert.Equal(InvocationCallerKind.Flow, audit.Caller);
        Assert.Equal("PM-01", audit.ResourceKey);
    }

    [Fact]
    public async Task InvalidArguments_DoNotReachEndpointButAreAudited()
    {
        var fixture = new InvokerFixture();
        var endpoint = new FakeDriverEndpoint();

        var result = await fixture.Invoker.InvokeAsync(
            Request("power.read", "{\"channel\":\"bad\"}"),
            endpoint);

        Assert.Equal(InvocationStatus.Failed, result.Status);
        Assert.Equal(InvocationErrorCode.InvalidArgument, result.Error!.Code);
        Assert.Equal(0, endpoint.InvocationCount);
        Assert.Single(fixture.Auditor.GetRecent());
    }

    [Fact]
    public async Task UnknownAction_ReturnsNotSupportedAndAudit()
    {
        var fixture = new InvokerFixture();
        var endpoint = new FakeDriverEndpoint();

        var result = await fixture.Invoker.InvokeAsync(Request("missing.action"), endpoint);

        Assert.Equal(InvocationStatus.Failed, result.Status);
        Assert.Equal(InvocationErrorCode.NotSupported, result.Error!.Code);
        Assert.Equal(0, endpoint.InvocationCount);
        Assert.Single(fixture.Auditor.GetRecent());
    }

    [Fact]
    public async Task InvalidOutput_ReturnsSchemaErrorAndAudit()
    {
        var fixture = new InvokerFixture();
        var endpoint = new FakeDriverEndpoint();
        endpoint.ReturnInvalidOutputOnce();

        var result = await fixture.Invoker.InvokeAsync(Request("power.read", "{\"channel\":0}"), endpoint);

        Assert.Equal(InvocationStatus.Failed, result.Status);
        Assert.Equal(InvocationErrorCode.InvalidOutput, result.Error!.Code);
        Assert.Equal(InvocationErrorCode.InvalidOutput.ToString(), fixture.Auditor.GetRecent()[0].ErrorCode);
    }

    [Fact]
    public async Task MismatchedRequestId_ReturnsInvalidOutput()
    {
        var fixture = new InvokerFixture();
        var endpoint = new FakeDriverEndpoint();
        endpoint.ReturnMismatchedRequestIdOnce();

        var result = await fixture.Invoker.InvokeAsync(Request("power.read", "{\"channel\":0}"), endpoint);

        Assert.Equal(InvocationStatus.Failed, result.Status);
        Assert.Equal(InvocationErrorCode.InvalidOutput, result.Error!.Code);
        Assert.Contains("MISMATCHED", result.Error.Message);
    }

    [Fact]
    public async Task BusyResource_DoesNotDispatchInvocation()
    {
        var fixture = new InvokerFixture();
        var endpoint = new FakeDriverEndpoint();
        var lease = await fixture.Scheduler.AcquireAsync(
            new ResourceLeaseRequest("PM-01", "other-debug", InvocationCallerKind.Debug));

        var result = await fixture.Invoker.InvokeAsync(
            Request("power.read", "{\"channel\":0}", DateTimeOffset.UtcNow.AddMilliseconds(30)),
            endpoint);

        Assert.Equal(InvocationStatus.Failed, result.Status);
        Assert.Equal(InvocationErrorCode.Busy, result.Error!.Code);
        Assert.Equal(0, endpoint.InvocationCount);
        lease.Dispose();
    }

    [Fact]
    public async Task Deadline_ReturnsTimedOutWithUnknownCompletion()
    {
        var fixture = new InvokerFixture();
        var endpoint = new FakeDriverEndpoint();
        endpoint.DelayNextInvocation(TimeSpan.FromMilliseconds(200));

        var result = await fixture.Invoker.InvokeAsync(
            Request("power.read", "{\"channel\":0}", DateTimeOffset.UtcNow.AddMilliseconds(100)),
            endpoint);

        Assert.Equal(InvocationStatus.TimedOut, result.Status);
        Assert.Equal(CompletionCertainty.Unknown, result.Completion);
        Assert.Single(fixture.Auditor.GetRecent());
    }

    [Fact]
    public async Task DriverConfirmedCancellation_ReturnsCancelled()
    {
        var fixture = new InvokerFixture();
        var endpoint = new FakeDriverEndpoint();
        endpoint.ConfirmCancellationOnNextInvocation();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(30));

        var result = await fixture.Invoker.InvokeAsync(
            Request("power.read", "{\"channel\":0}"),
            endpoint,
            cts.Token);

        Assert.Equal(InvocationStatus.Cancelled, result.Status);
        Assert.Equal(CompletionCertainty.Certain, result.Completion);
    }

    [Fact]
    public async Task CancellationWithoutDriverConfirmation_ReturnsIndeterminate()
    {
        var fixture = new InvokerFixture();
        var endpoint = new FakeDriverEndpoint();
        endpoint.DelayNextInvocation(TimeSpan.FromMilliseconds(100));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(20));

        var result = await fixture.Invoker.InvokeAsync(
            Request("power.read", "{\"channel\":0}"),
            endpoint,
            cts.Token);

        Assert.Equal(InvocationStatus.Indeterminate, result.Status);
        Assert.Equal(CompletionCertainty.Unknown, result.Completion);
    }

    [Fact]
    public async Task ReadProperty_ReturnsWholeObject()
    {
        var fixture = new InvokerFixture();
        var endpoint = new FakeDriverEndpoint();

        var result = await fixture.Invoker.ReadPropertyAsync(
            new PropertyReadRequest(
                "REQ-PROP-READ",
                "PM-01",
                "power.reading",
                new InvocationContext(InvocationCallerKind.Debug)),
            endpoint);

        Assert.Equal(InvocationStatus.Succeeded, result.Status);
        Assert.Equal(-10, result.Output!.Value.GetProperty("value").GetDouble());
        Assert.Equal("power.read", endpoint.LastRequest!.ActionId);
    }

    [Fact]
    public async Task ReadWavelengthProperty_ExtractsBoundValuePath()
    {
        var fixture = new InvokerFixture();
        var endpoint = new FakeDriverEndpoint();

        var result = await fixture.Invoker.ReadPropertyAsync(
            new PropertyReadRequest(
                "REQ-WAVELENGTH",
                "PM-01",
                "wavelength.setting",
                new InvocationContext(InvocationCallerKind.Debug)),
            endpoint);

        Assert.Equal(InvocationStatus.Succeeded, result.Status);
        Assert.Equal(1550, result.Output!.Value.GetDouble());
    }

    [Fact]
    public async Task WriteWavelengthProperty_MergesValueIntoBoundAction()
    {
        var fixture = new InvokerFixture();
        var endpoint = new FakeDriverEndpoint();

        var result = await fixture.Invoker.WritePropertyAsync(
            new PropertyWriteRequest(
                "REQ-WRITE",
                "PM-01",
                "wavelength.setting",
                Parse("1552"),
                new InvocationContext(InvocationCallerKind.Debug)),
            endpoint);

        Assert.Equal(InvocationStatus.Succeeded, result.Status);
        Assert.Equal("wavelength.set", endpoint.LastRequest!.ActionId);
        Assert.Equal(1552, endpoint.LastRequest.Arguments.GetProperty("wavelengthNm").GetDouble());
    }

    [Fact]
    public async Task WriteProperty_InvalidValueIsRejectedBeforeEndpoint()
    {
        var fixture = new InvokerFixture();
        var endpoint = new FakeDriverEndpoint();

        var result = await fixture.Invoker.WritePropertyAsync(
            new PropertyWriteRequest(
                "REQ-WRITE-INVALID",
                "PM-01",
                "wavelength.setting",
                Parse("0"),
                new InvocationContext(InvocationCallerKind.Debug)),
            endpoint);

        Assert.Equal(InvocationStatus.Failed, result.Status);
        Assert.Equal(InvocationErrorCode.InvalidArgument, result.Error!.Code);
        Assert.Equal(0, endpoint.InvocationCount);
    }

    [Fact]
    public async Task ConformanceRunner_ExecutesCoreChecks()
    {
        var fixture = new InvokerFixture();
        var endpoint = new FakeDriverEndpoint();
        var runner = new DriverConformanceRunner(fixture.Invoker);

        var report = await runner.RunAsync(fixture.Instance, endpoint, endpoint);

        Assert.True(report.Succeeded);
        Assert.Contains(report.Checks, check => check.Name == "action" && check.Status == ConformanceCheckStatus.Passed);
        Assert.Contains(report.Checks, check => check.Name == "invalid-arguments" && check.Status == ConformanceCheckStatus.Passed);
        Assert.Contains(report.Checks, check => check.Name == "invalid-output" && check.Status == ConformanceCheckStatus.Passed);
        Assert.Contains(report.Checks, check => check.Name == "timeout" && check.Status == ConformanceCheckStatus.Passed);
        Assert.Contains(report.Checks, check => check.Name == "cancellation" && check.Status == ConformanceCheckStatus.Passed);
        Assert.Contains(report.Checks, check => check.Name == "events" && check.Status == ConformanceCheckStatus.Skipped);
    }

    [Fact]
    public async Task ConformanceRunner_ValidatesEventPayload()
    {
        var fixture = new InvokerFixture();
        var endpoint = new FakeDriverEndpoint();
        var eventDescriptor = new EventDescriptor(
            "health.changed",
            "Health changed",
            new ValueSchema(
                SchemaType.Object,
                new Dictionary<string, ValueSchema> { ["state"] = new(SchemaType.String) },
                Required: ["state"]));
        var contract = fixture.Instance.Package.Contract;
        var contractWithEvent = contract with
        {
            Capabilities = contract.Capabilities with { Events = [eventDescriptor] }
        };
        var instance = fixture.Instance with
        {
            Package = fixture.Instance.Package with { Contract = contractWithEvent }
        };
        endpoint.QueueEvent(new DriverEventEnvelope(
            "PM-01",
            "health.changed",
            Parse("{\"state\":\"online\"}"),
            DateTimeOffset.UtcNow));
        var runner = new DriverConformanceRunner(fixture.Invoker);

        var report = await runner.RunAsync(instance, endpoint, endpoint);

        var eventCheck = Assert.Single(report.Checks, check => check.Name == "events");
        Assert.Equal(ConformanceCheckStatus.Passed, eventCheck.Status);
    }

    private static InvokeRequest Request(
        string actionId,
        string? arguments = null,
        DateTimeOffset? deadline = null) =>
        new(
            Guid.NewGuid().ToString("N"),
            "PM-01",
            actionId,
            Parse(arguments ?? "{\"channel\":0}"),
            new InvocationContext(
                InvocationCallerKind.Flow,
                null,
                null,
                "NODE-1",
                "operator-a"),
            deadline);

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private sealed class InvokerFixture
    {
        public InvokerFixture()
        {
            var catalog = new DriverPackageCatalog();
            catalog.Scan(Path.Combine(AppContext.BaseDirectory, "Samples"));
            Instances = new DeviceInstanceRegistry(catalog);
            Instance = Instances.Register(new DeviceInstanceDefinition("PM-01", "simulator.power-meter", "1.0.0"));
            Scheduler = new ResourceScheduler();
            Auditor = new InMemoryControlOperationAuditor();
            Invoker = new GenericInvoker(Instances, Scheduler, Auditor);
        }

        public DeviceInstanceRegistry Instances { get; }
        public DeviceInstance Instance { get; }
        public ResourceScheduler Scheduler { get; }
        public InMemoryControlOperationAuditor Auditor { get; }
        public GenericInvoker Invoker { get; }
    }
}
