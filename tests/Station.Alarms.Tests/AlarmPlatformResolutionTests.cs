using Device.Contracts.Tags;
using Device.Tags;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Station.Workflow;

namespace Station.Alarms.Tests;

/// <summary>
/// AddAlarmPlatform must resolve without a circular IAlarmEngine ↔ AlarmHistoryRecorder graph.
/// A hang here is the station UI never appearing: MainWindow construction asks for IAlarmEngine
/// on the WPF dispatcher and never returns.
/// </summary>
public sealed class AlarmPlatformResolutionTests
{
    [Fact]
    public void Resolving_alarm_engine_completes_and_records_startup_triggers()
    {
        var tags = new InMemoryTagStore();
        tags.Publish(new TagSnapshot("PM-01.Power", "x", "dBm", TagQuality.Bad, DateTimeOffset.UtcNow));

        using var provider = BuildProvider(tags);
        var engine = ResolveWithin(provider, sp => sp.GetRequiredService<IAlarmEngine>());

        var active = Assert.Single(engine.ActiveAlarms);
        Assert.Equal("PM-01.State.Quality", active.AlarmId);

        var history = provider.GetRequiredService<IAlarmHistoryStore>();
        var triggered = Assert.Single(history.Query(new AlarmHistoryQuery { MaxCount = 10 }));
        Assert.Equal(AlarmEventKind.Triggered, triggered.EventKind);
        Assert.Equal("PM-01.State.Quality", triggered.AlarmId);

        Assert.Same(
            provider.GetRequiredService<AlarmHistoryRecorder>(),
            provider.GetRequiredService<AlarmHistoryRecorder>());
    }

    [Fact]
    public void Alarm_interlock_is_registered_alongside_an_existing_workflow_interlock()
    {
        var tags = new InMemoryTagStore();
        using var provider = BuildProvider(tags, services =>
            services.AddSingleton<IWorkflowInterlock, AlwaysSatisfiedInterlock>());

        ResolveWithin(provider, sp => sp.GetRequiredService<IAlarmEngine>());

        var names = provider.GetServices<IWorkflowInterlock>().Select(i => i.Name).ToArray();
        Assert.Contains("AlwaysSatisfied", names);
        Assert.Contains("NoActiveAlarms", names);
    }

    private static ServiceProvider BuildProvider(
        ITagStore tags,
        Action<IServiceCollection>? configure = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Tags:Entries:0:TagId"] = "PM-01.Power",
                ["Tags:Entries:0:DeviceId"] = "PM-01",
                ["Tags:Entries:0:Capability"] = "IOpticalPowerMeter",
                ["Tags:Entries:0:Operation"] = "ReadPower",
                ["Alarms:History:Enabled"] = "false",
                ["Alarms:Entries:0:AlarmId"] = "PM-01.State.Quality",
                ["Alarms:Entries:0:SourceTagId"] = "PM-01.Power",
                ["Alarms:Entries:0:Kind"] = "Quality",
                ["Alarms:Entries:0:Severity"] = "Warning",
                ["Alarms:Entries:0:BlocksStart"] = "false"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<ITagStore>(tags);
        configure?.Invoke(services);
        services.AddAlarmPlatform(configuration);
        return services.BuildServiceProvider();
    }

    private static T ResolveWithin<T>(IServiceProvider provider, Func<IServiceProvider, T> resolve)
    {
        var task = Task.Run(() => resolve(provider));
        Assert.True(
            task.Wait(TimeSpan.FromSeconds(5)),
            "Alarm platform resolution hung — IAlarmEngine and AlarmHistoryRecorder must not resolve each other.");
        return task.Result;
    }

    private sealed class AlwaysSatisfiedInterlock : IWorkflowInterlock
    {
        public string Name => "AlwaysSatisfied";

        public bool IsSatisfied(out string? reason)
        {
            reason = null;
            return true;
        }
    }
}
