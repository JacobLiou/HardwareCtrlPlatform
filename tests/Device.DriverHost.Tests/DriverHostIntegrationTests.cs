using System.Text.Json;
using Device.Plugin.Contracts;
using Device.Plugin.Runtime;

namespace Device.DriverHost.Tests;

public sealed class DriverHostIntegrationTests
{
    [Fact]
    public async Task ExternalProcess_CompletesLifecycleInvocationAndEvents()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var supervisor = new DriverHostSupervisor(CreateStartInfo());
        await using var _ = supervisor;
        var endpoint = await supervisor.StartAsync(timeout.Token);
        var instance = CreateInstance();

        var connected = await endpoint.ConnectAsync(instance, timeout.Token);
        Assert.True(connected.Success, connected.Message);

        var health = await endpoint.GetHealthAsync(instance, timeout.Token);
        Assert.True(health.IsHealthy, health.Message);

        var result = await endpoint.InvokeAsync(CreateRequest(), instance, timeout.Token);
        Assert.Equal(InvocationStatus.Succeeded, result.Status);
        Assert.Equal(-10, result.Output!.Value.GetProperty("value").GetDouble());

        DriverEventEnvelope? received = null;
        await foreach (var envelope in endpoint.SubscribeAsync(instance, ["health.changed"], timeout.Token))
        {
            received = envelope;
            break;
        }

        Assert.NotNull(received);
        Assert.Equal("online", received.Payload.GetProperty("state").GetString());

        var disconnected = await endpoint.DisconnectAsync(instance, timeout.Token);
        Assert.True(disconnected.Success, disconnected.Message);
        await supervisor.StopAsync(timeout.Token);
        Assert.True(supervisor.HasExited);
    }

    [Fact]
    public async Task ProcessCrashDuringInvocation_ReturnsIndeterminateWithoutCrashingCaller()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var supervisor = new DriverHostSupervisor(CreateStartInfo(delayMs: 2000));
        await using var _ = supervisor;
        var endpoint = await supervisor.StartAsync(timeout.Token);
        var instance = CreateInstance();
        Assert.True((await endpoint.ConnectAsync(instance, timeout.Token)).Success);

        var pending = endpoint.InvokeAsync(CreateRequest(), instance, timeout.Token);
        await WaitUntilAsync(
            () => supervisor.StandardOutput.Contains("INVOKE_START", StringComparison.Ordinal),
            TimeSpan.FromSeconds(3));
        supervisor.Kill();
        var result = await pending.WaitAsync(timeout.Token);

        Assert.Equal(InvocationStatus.Indeterminate, result.Status);
        Assert.Equal(CompletionCertainty.Unknown, result.Completion);

        var health = await endpoint.GetHealthAsync(instance, timeout.Token);
        Assert.False(health.IsHealthy);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var started = DateTimeOffset.UtcNow;
        while (!condition())
        {
            if (DateTimeOffset.UtcNow - started > timeout)
            {
                throw new TimeoutException("The test driver did not report invocation start before timeout.");
            }

            await Task.Delay(20);
        }
    }

    private static DriverHostStartInfo CreateStartInfo(int delayMs = 0)
    {
        var pipeName = "hardwarectrl-test-" + Guid.NewGuid().ToString("N");
        var driverPath = Path.Combine(AppContext.BaseDirectory, "Device.DriverHost.TestDriver.exe");
        var manifestPath = Path.Combine(AppContext.BaseDirectory, "Samples", "simulator-driver.manifest.json");
        var arguments = $"--pipe \"{pipeName}\" --manifest \"{manifestPath}\"";
        return new DriverHostStartInfo(
            driverPath,
            arguments,
            pipeName,
            "simulator.power-meter",
            "1.0.0",
            AppContext.BaseDirectory,
            StartupTimeout: TimeSpan.FromSeconds(5),
            ConnectionTimeout: TimeSpan.FromMilliseconds(300),
            HeartbeatInterval: TimeSpan.FromMilliseconds(500),
            Environment: new Dictionary<string, string>
            {
                ["TEST_DRIVER_DELAY_MS"] = delayMs.ToString()
            });
    }

    private static DeviceInstance CreateInstance()
    {
        var manifestPath = Path.Combine(AppContext.BaseDirectory, "Samples", "simulator-driver.manifest.json");
        var contract = DriverContractLoader.Load(manifestPath);
        var package = new DriverPackageInfo(contract, "test", manifestPath, "test");
        return new DeviceInstance(
            new DeviceInstanceDefinition("PM-01", "simulator.power-meter", "1.0.0"),
            package);
    }

    private static InvokeRequest CreateRequest() => new(
        Guid.NewGuid().ToString("N"),
        "PM-01",
        "power.read",
        JsonDocument.Parse("{\"channel\":0}").RootElement.Clone(),
        new InvocationContext(InvocationCallerKind.Debug));
}
