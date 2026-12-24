using System.IO;
using Device.Contracts.Tags;
using Device.Tags;
using Microsoft.Extensions.Configuration;
using Station.Alarms;
using Station.App.Plugin;

namespace Station.App.Tests;

public sealed class GenericTagBridgeIntegrationTests
{
    [Fact]
    public async Task PluginRuntimeHost_StartsAndStopsBridgeWithExistingAlarmEngine()
    {
        var store = new InMemoryTagStore();
        var alarms = new AlarmEngine(store, new[]
        {
            new AlarmDefinition
            {
                AlarmId = "PowerHigh",
                SourceTagId = "PM-01.Power",
                Kind = AlarmKind.Threshold,
                Comparator = AlarmComparator.Above,
                High = -15,
                Latching = false
            }
        });
        await using var host = new PluginRuntimeHost(CreateConfiguration(), store);

        await host.StartAsync();
        await WaitUntilAsync(
            () => store.TryGet("PM-01.Power", out var tag) && tag!.Quality == TagQuality.Good,
            TimeSpan.FromSeconds(5));

        Assert.Equal(-10, Convert.ToDouble(store.Snapshot().Single(tag => tag.TagId == "PM-01.Power").Value));
        Assert.Contains(alarms.ActiveAlarms, alarm => alarm.Definition.AlarmId == "PowerHigh");
        Assert.Contains("PM-01.Power", host.SupersededLegacyTagIds);
        Assert.Contains("PM-01.State", host.SupersededLegacyTagIds);
        Assert.True(host.TagBridge.IsRunning);

        await WaitUntilAsync(
            () => store.TryGet("PM-01.State", out var tag) && tag!.Quality == TagQuality.Good,
            TimeSpan.FromSeconds(5));
        Assert.Equal("online", store.Snapshot().Single(tag => tag.TagId == "PM-01.State").Value);

        await host.StopAsync();
        Assert.False(host.TagBridge.IsRunning);
        Assert.Null(host.Endpoint);
    }

    private static IConfiguration CreateConfiguration()
    {
        var packageRoot = Path.Combine(FindRepositoryRoot(), "drivers");
        return new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Plugin:PackageRoot"] = packageRoot,
                ["Plugin:DriverId"] = "simulator.power-meter",
                ["Plugin:DriverVersion"] = "1.0.0",
                ["Plugin:InstanceId"] = "PM-01",
                ["Plugin:Tags:0:TagId"] = "PM-01.Power",
                ["Plugin:Tags:0:PropertyId"] = "power.reading",
                ["Plugin:Tags:0:Access"] = "Read",
                ["Plugin:Tags:0:PeriodMs"] = "100",
                ["Plugin:Tags:0:StaleAfterMs"] = "500",
                ["Plugin:Tags:0:Unit"] = "dBm",
                ["Plugin:Tags:0:ValuePath"] = "value",
                ["Plugin:Tags:0:SupersedeLegacy"] = "true",
                ["Plugin:Tags:1:TagId"] = "PM-01.Wavelength",
                ["Plugin:Tags:1:PropertyId"] = "wavelength.setting",
                ["Plugin:Tags:1:Access"] = "ReadWrite",
                ["Plugin:Tags:1:PeriodMs"] = "500",
                ["Plugin:Tags:1:Unit"] = "nm",
                ["Plugin:Events:0:TagId"] = "PM-01.State",
                ["Plugin:Events:0:EventId"] = "health.changed",
                ["Plugin:Events:0:ValuePath"] = "state",
                ["Plugin:Events:0:SupersedeLegacy"] = "true"
            })
            .Build();
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var started = DateTimeOffset.UtcNow;
        while (!condition())
        {
            if (DateTimeOffset.UtcNow - started > timeout)
            {
                throw new TimeoutException("Condition was not satisfied before timeout.");
            }

            await Task.Delay(20);
        }
    }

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
