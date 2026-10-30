using Device.Contracts.Tags;
using Device.Tags;
using Microsoft.Extensions.Configuration;
using Station.Alarms;
using Station.App.ViewModels;
using Station.App.Workflow;
using Station.Workflow;

namespace Station.App.Tests;

/// <summary>P7 vertical: alarm triggers → Start rejected → acknowledge → Start allowed again.</summary>
public sealed class AlarmIntegrationTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.UtcNow;

    private static IConfiguration CreateConfig() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Station:DisplayName"] = "Alarm Test Station"
            })
            .Build();

    private static TagSnapshot Snap(object? value, TagQuality quality, DateTimeOffset? at = null) =>
        new("PM-01.Power", value, "dBm", quality, at ?? T0);

    [Fact]
    public async Task Active_alarm_rejects_start_until_acknowledged()
    {
        var tags = new InMemoryTagStore();
        tags.Publish(Snap(-3.25, TagQuality.Good));

        var engine = new AlarmEngine(tags, new[]
        {
            new AlarmDefinition { AlarmId = "A1", SourceTagId = "PM-01.Power", Kind = AlarmKind.Quality }
        });
        var workflow = new TemplateStationWorkflow(tags, new IWorkflowInterlock[]
        {
            new TagsReadyInterlock(tags),
            new NoActiveAlarmsInterlock(engine)
        });
        var vm = new MainViewModel(workflow, CreateConfig(), new Device.Hosting.DeviceRegistrationSummary(1), alarmEngine: engine);

        // No alarms: run completes.
        await vm.StartCommand.ExecuteAsync(null);
        Assert.Equal(3, vm.Steps.Count);
        Assert.False(vm.HasActiveAlarms);

        // Quality goes bad → alarm triggers, banner + list appear.
        tags.Publish(Snap("x", TagQuality.Bad, T0.AddSeconds(1)));
        Assert.True(vm.HasActiveAlarms);
        var row = Assert.Single(vm.Alarms);
        Assert.Equal("A1", row.AlarmId);
        Assert.True(row.CanAck);
        Assert.Contains("A1", vm.AlarmBannerText, StringComparison.Ordinal);
        Assert.Contains(vm.RunLog, line => line.Contains("Alarm triggered: A1", StringComparison.Ordinal));

        // Start is rejected by the interlock and surfaced as interlock text.
        await vm.StartCommand.ExecuteAsync(null);
        Assert.Contains("NoActiveAlarms", vm.InterlockText, StringComparison.Ordinal);
        Assert.Equal(WorkstationState.Idle, workflow.State);

        // Condition clears, operator acknowledges all → alarm released.
        tags.Publish(Snap(-3.25, TagQuality.Good, T0.AddSeconds(2)));
        vm.AcknowledgeAllAlarmsCommand.Execute(null);
        Assert.False(vm.HasActiveAlarms);
        Assert.Empty(vm.Alarms);
        Assert.Equal("", vm.AlarmBannerText);

        // Start allowed again; new run resets the step list.
        await vm.StartCommand.ExecuteAsync(null);
        Assert.Equal(3, vm.Steps.Count);
        Assert.Equal("", vm.InterlockText);
    }

    [Fact]
    public void Single_ack_marks_row_and_clears_when_condition_has_cleared()
    {
        var tags = new InMemoryTagStore();
        var engine = new AlarmEngine(tags, new[]
        {
            new AlarmDefinition
            {
                AlarmId = "A1", SourceTagId = "PM-01.Power", Kind = AlarmKind.Quality, Latching = true
            }
        });
        var vm = new MainViewModel(
            new TemplateStationWorkflow(tags, new[] { new NoActiveAlarmsInterlock(engine) }),
            CreateConfig(),
            new Device.Hosting.DeviceRegistrationSummary(1),
            alarmEngine: engine);

        tags.Publish(Snap("x", TagQuality.Bad, T0));
        Assert.Single(vm.Alarms);

        vm.AcknowledgeAlarmCommand.Execute("A1");

        var row = Assert.Single(vm.Alarms);
        Assert.Equal("ACK", row.AckText);
        Assert.False(row.CanAck);

        // Latched alarm: still active until the condition clears.
        tags.Publish(Snap(-3.25, TagQuality.Good, T0.AddSeconds(1)));
        Assert.False(vm.HasActiveAlarms);
        Assert.Empty(vm.Alarms);
    }

    [Fact]
    public async Task Non_blocking_alarm_shows_banner_but_does_not_reject_start()
    {
        var tags = new InMemoryTagStore();
        // A second Good tag keeps TagsReady satisfied while the watched tag goes bad.
        tags.Publish(new TagSnapshot("PM-01.State", "OK", null, TagQuality.Good, T0));
        tags.Publish(Snap(-3.25, TagQuality.Good));

        var engine = new AlarmEngine(tags, new[]
        {
            new AlarmDefinition
            {
                AlarmId = "W1", SourceTagId = "PM-01.Power", Kind = AlarmKind.Quality,
                BlocksStart = false, Latching = false
            }
        });
        var workflow = new TemplateStationWorkflow(tags, new IWorkflowInterlock[]
        {
            new TagsReadyInterlock(tags),
            new NoActiveAlarmsInterlock(engine)
        });
        var vm = new MainViewModel(workflow, CreateConfig(), new Device.Hosting.DeviceRegistrationSummary(1), alarmEngine: engine);

        tags.Publish(Snap("x", TagQuality.Bad, T0.AddSeconds(1)));
        Assert.True(vm.HasActiveAlarms);
        Assert.Contains("W1", vm.AlarmBannerText, StringComparison.Ordinal);

        // Warning with BlocksStart=false does not gate Start.
        await workflow.StartAsync();
        Assert.Equal(WorkstationState.Idle, workflow.State);
    }
}
