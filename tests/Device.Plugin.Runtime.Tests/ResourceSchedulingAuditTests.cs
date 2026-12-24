using System.Text.Json;
using Device.Plugin.Contracts;

namespace Device.Plugin.Runtime.Tests;

public sealed class ResourceSchedulingAuditTests
{
    [Fact]
    public async Task SameResource_SecondCallerWaitsUntilLeaseReleased()
    {
        var scheduler = new ResourceScheduler();
        var first = await scheduler.AcquireAsync(Request("PM", "debug-a"));
        var secondTask = scheduler.AcquireAsync(Request("PM", "flow-b"));

        await Task.Delay(40);
        Assert.False(secondTask.IsCompleted);
        var active = Assert.Single(scheduler.ActiveLeases());
        Assert.Equal("debug-a", active.OwnerId);

        first.Dispose();
        using var second = await secondTask.WaitAsync(TimeSpan.FromSeconds(1));
        Assert.Equal("flow-b", second.Snapshot.OwnerId);
        Assert.Equal("debug-a", first.Snapshot.OwnerId);
    }

    [Fact]
    public async Task DifferentResources_CanBeHeldConcurrently()
    {
        var scheduler = new ResourceScheduler();
        using var first = await scheduler.AcquireAsync(Request("PM", "debug-a"));
        using var second = await scheduler.AcquireAsync(Request("TLS", "flow-b"))
            .WaitAsync(TimeSpan.FromSeconds(1));

        Assert.Equal(2, scheduler.ActiveLeases().Count);
    }

    [Fact]
    public async Task WaitTimeout_ReportsCurrentOwnerAndAllowsLaterAcquisition()
    {
        var scheduler = new ResourceScheduler();
        var held = await scheduler.AcquireAsync(Request("PM", "debug-a"));

        var exception = await Assert.ThrowsAsync<ResourceBusyException>(() =>
            scheduler.AcquireAsync(Request("PM", "flow-b", TimeSpan.FromMilliseconds(20))));

        Assert.Equal("PM", exception.ResourceKey);
        Assert.Equal("debug-a", exception.CurrentOwner);
        held.Dispose();
        using var next = await scheduler.AcquireAsync(Request("PM", "flow-b"));
        Assert.Equal("flow-b", next.Snapshot.OwnerId);
    }

    [Fact]
    public async Task CallerCancellation_DoesNotReleaseExistingOwnerLease()
    {
        var scheduler = new ResourceScheduler();
        var held = await scheduler.AcquireAsync(Request("PM", "debug-a"));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(30));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            scheduler.AcquireAsync(Request("PM", "flow-b"), cts.Token));

        Assert.Equal("debug-a", Assert.Single(scheduler.ActiveLeases()).OwnerId);
        held.Dispose();
        using var next = await scheduler.AcquireAsync(Request("PM", "flow-b"));
        Assert.NotNull(next);
    }

    [Fact]
    public async Task LeaseDispose_IsIdempotent()
    {
        var scheduler = new ResourceScheduler();
        var lease = await scheduler.AcquireAsync(Request("PM", "debug-a"));
        lease.Dispose();
        lease.Dispose();

        Assert.Empty(scheduler.ActiveLeases());
        using var next = await scheduler.AcquireAsync(Request("PM", "flow-b"));
        Assert.NotNull(next);
    }

    [Fact]
    public void RetryGuard_EnforcesCompletionAndDispatchRules()
    {
        var contract = LoadPowerMeter();
        var read = contract.Capabilities.Actions[0];
        var write = contract.Capabilities.Actions[1] with { RetrySafety = RetrySafety.BeforeDispatchOnly };
        var failed = FailedResult();

        Assert.True(RetryGuard.CanRetryAutomatically(failed, read, wasDispatched: true));
        Assert.False(RetryGuard.CanRetryAutomatically(failed, write, wasDispatched: true));
        Assert.True(RetryGuard.CanRetryAutomatically(failed, write, wasDispatched: false));
        Assert.False(RetryGuard.CanRetryAutomatically(
            failed,
            read with { RetrySafety = RetrySafety.NotAllowed },
            wasDispatched: false));

        var indeterminate = InvocationResult.Indeterminate(
            "REQ",
            new InvocationError(InvocationErrorCode.CommunicationError, "lost"),
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);
        Assert.False(RetryGuard.CanRetryAutomatically(indeterminate, read, wasDispatched: false));

        var timedOut = InvocationResult.TimedOut("REQ", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        Assert.False(RetryGuard.CanRetryAutomatically(timedOut, read, wasDispatched: false));
    }

    [Fact]
    public void AuditFactory_CapturesFlowContextAndRedactsSecrets()
    {
        var contract = LoadPowerMeter();
        var secretParameter = new ConnectionParameterDescriptor(
            "password",
            "Password",
            new ValueSchema(SchemaType.String),
            Secret: true);
        var contractWithSecret = contract with
        {
            Capabilities = contract.Capabilities with
            {
                Connection = new ConnectionDescriptor([secretParameter])
            }
        };
        var package = new DriverPackageInfo(contractWithSecret, "package", "manifest", new string('a', 64));
        var definition = new DeviceInstanceDefinition(
            "PM-01",
            "simulator.power-meter",
            "1.0.0",
            new Dictionary<string, JsonElement?> { ["password"] = Parse("\"super-secret\"") },
            new Dictionary<string, string> { ["password"] = "secret://pm/password" },
            "PM-RESOURCE");
        var instance = new DeviceInstance(definition, package);
        var runId = Guid.NewGuid();
        var request = new InvokeRequest(
            "REQ-SECRET",
            "PM-01",
            "power.read",
            Parse("{}"),
            new InvocationContext(
                InvocationCallerKind.Flow,
                null,
                runId,
                "NODE-READ",
                "operator-a",
                "PrimaryMeter"));
        var result = InvocationResult.Failed(
            "REQ-SECRET",
            new InvocationError(
                InvocationErrorCode.DriverError,
                "super-secret / secret://pm/password"),
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddMilliseconds(25));

        var entry = ControlOperationAuditEntryFactory.Create(request, instance, result);

        Assert.Equal("REQ-SECRET", entry.RequestId);
        Assert.Equal(runId, entry.RunId);
        Assert.Equal("NODE-READ", entry.NodeId);
        Assert.Equal("PrimaryMeter", entry.DeviceAlias);
        Assert.Equal("PM-RESOURCE", entry.ResourceKey);
        Assert.DoesNotContain("super-secret", entry.Message);
        Assert.DoesNotContain("secret://pm/password", entry.Message);
        Assert.Contains("***", entry.Message);
        Assert.Equal(25, entry.DurationMs, 1);
    }

    [Fact]
    public void AuditFactory_CanRedactResolvedSecretSuppliedByCaller()
    {
        var contract = LoadPowerMeter();
        var package = new DriverPackageInfo(contract, "package", "manifest", new string('a', 64));
        var instance = new DeviceInstance(
            new DeviceInstanceDefinition("PM-01", "simulator.power-meter", "1.0.0"),
            package);
        var request = new InvokeRequest(
            "REQ-SECRET",
            "PM-01",
            "power.read",
            Parse("{}"),
            new InvocationContext(InvocationCallerKind.Debug));
        var result = InvocationResult.Failed(
            "REQ-SECRET",
            new InvocationError(InvocationErrorCode.DriverError, "resolved-secret"),
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);

        var entry = ControlOperationAuditEntryFactory.Create(
            request,
            instance,
            result,
            ["resolved-secret"]);

        Assert.Equal("***", entry.Message);
    }

    [Fact]
    public void InMemoryAudit_IsBoundedAndReturnsNewestFirst()
    {
        var auditor = new InMemoryControlOperationAuditor(capacity: 2);
        var entry = AuditEntry();
        auditor.Record(entry with { RequestId = "REQ-1" });
        auditor.Record(entry with { RequestId = "REQ-2" });
        auditor.Record(entry with { RequestId = "REQ-3" });

        var recent = auditor.GetRecent();
        Assert.Equal(2, recent.Count);
        Assert.Equal("REQ-3", recent[0].RequestId);
        Assert.Equal("REQ-2", recent[1].RequestId);
    }

    private static ResourceLeaseRequest Request(string key, string owner, TimeSpan? timeout = null) =>
        new(key, owner, InvocationCallerKind.Debug, owner, timeout);

    private static InvocationResult FailedResult() => InvocationResult.Failed(
        "REQ",
        new InvocationError(InvocationErrorCode.DriverError, "failed"),
        DateTimeOffset.UtcNow,
        DateTimeOffset.UtcNow);

    private static ControlOperationAuditEntry AuditEntry() => new(
        DateTimeOffset.UtcNow,
        "REQ",
        "PM-01",
        null,
        "PM",
        "power.read",
        "simulator.power-meter",
        "1.0.0",
        InvocationCallerKind.Debug,
        null,
        null,
        null,
        InvocationStatus.Failed,
        CompletionCertainty.Certain,
        "DriverError",
        null,
        1);

    private static DriverContract LoadPowerMeter() => DriverContractLoader.Load(
        Path.Combine(AppContext.BaseDirectory, "Samples", "simulator-driver.manifest.json"));

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();
}
