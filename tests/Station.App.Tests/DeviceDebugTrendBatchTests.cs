using Device.Contracts.Tags;
using Device.Hosting;
using Device.Server.Registry;
using Device.Simulators;
using Device.Tags;
using Microsoft.Extensions.DependencyInjection;
using Station.App.ViewModels;
using Station.Shell;

namespace Station.App.Tests;

/// <summary>Debug console P6 features: tag trend history + batch write.</summary>
public sealed class DeviceDebugTrendBatchTests
{
    private readonly IServiceProvider _provider;

    public DeviceDebugTrendBatchTests()
    {
        var services = new ServiceCollection();
        services.AddOptions();
        services.AddDevicePlatform(o =>
        {
            o.Entries.Add(new DeviceEntryOptions
            {
                DeviceId = "PM-01",
                DeviceType = "OpticalPowerMeter",
                Provider = "Simulator",
                DriverName = SimulatorDriverResolver.PowerMeterDriver
            });
            o.Entries.Add(new DeviceEntryOptions
            {
                DeviceId = "TLS-01",
                DeviceType = "LaserSource",
                Provider = "Simulator",
                DriverName = SimulatorDriverResolver.LaserDriver
            });
        });
        // Slow poller period; hosted service never starts in these tests, so the
        // store content is fully controlled by manual Publish + RefreshLiveTags.
        services.AddTagDataPlane(o =>
        {
            o.DefaultPeriodMs = 60_000;
            o.Entries.Add(new TagEntryOptions
            {
                TagId = "PM-01.Power",
                DeviceId = "PM-01",
                Access = "Read",
                Capability = "IOpticalPowerMeter",
                Operation = "ReadPower",
                Unit = "dBm"
            });
            o.Entries.Add(new TagEntryOptions
            {
                TagId = "TLS-01.Output",
                DeviceId = "TLS-01",
                Access = "Write",
                Capability = "ILaserSource",
                Operation = "SetOutput"
            });
        });

        _provider = services.BuildServiceProvider();
    }

    private DeviceDebugViewModel CreateViewModel()
    {
        var client = _provider.GetRequiredService<Device.Client.IUdlServerClient>();
        var definitions = _provider.GetRequiredService<IReadOnlyList<DeviceDefinition>>();
        var tagStore = _provider.GetRequiredService<ITagStore>();
        var tagWriter = _provider.GetRequiredService<ITagWriter>();
        var tagRegistry = _provider.GetRequiredService<ITagRegistry>();
        return new DeviceDebugViewModel(client, definitions, tagStore: tagStore, tagWriter: tagWriter, tagRegistry: tagRegistry);
    }

    [Fact]
    public void Trend_accumulates_fresh_good_samples_for_selected_tag()
    {
        var vm = CreateViewModel();
        var store = _provider.GetRequiredService<ITagStore>();

        vm.SelectedLiveTag = vm.LiveTags.Single(r => r.TagId == "PM-01.Power");
        Assert.Equal("PM-01.Power", vm.TrendTagId);

        var t0 = DateTimeOffset.UtcNow;
        for (var i = 1; i <= 5; i++)
        {
            store.Publish(new TagSnapshot("PM-01.Power", i * 1.0, "dBm", TagQuality.Good, t0.AddSeconds(i)));
            // Mirror the 250ms UI tick: sample the store after each fresh publish.
            vm.RefreshLiveTagsCommand.Execute(null);
        }

        Assert.Equal(5, vm.TrendValues.Count);
        Assert.Equal(5, vm.TrendValues[^1]);
    }

    [Fact]
    public void Trend_ignores_stale_repeats_and_bad_quality()
    {
        var vm = CreateViewModel();
        var store = _provider.GetRequiredService<ITagStore>();
        vm.SelectedLiveTag = vm.LiveTags.Single(r => r.TagId == "PM-01.Power");

        var t = DateTimeOffset.UtcNow;
        store.Publish(new TagSnapshot("PM-01.Power", 1.0, "dBm", TagQuality.Good, t));
        vm.RefreshLiveTagsCommand.Execute(null);
        Assert.Single(vm.TrendValues);

        // Same snapshot again (250ms UI tick between poller updates): no duplicate.
        vm.RefreshLiveTagsCommand.Execute(null);
        Assert.Single(vm.TrendValues);

        // Bad quality value: recorded as row quality, not as trend sample.
        store.Publish(new TagSnapshot("PM-01.Power", 2.0, "dBm", TagQuality.Bad, t.AddSeconds(1)));
        vm.RefreshLiveTagsCommand.Execute(null);
        Assert.Single(vm.TrendValues);
        var row = vm.LiveTags.Single(r => r.TagId == "PM-01.Power");
        Assert.Equal(ShellStatus.Bad, row.QualityLight);
    }

    [Fact]
    public void Trend_skips_non_numeric_values()
    {
        var vm = CreateViewModel();
        var store = _provider.GetRequiredService<ITagStore>();
        vm.SelectedLiveTag = vm.LiveTags.Single(r => r.TagId == "PM-01.Power");

        store.Publish(new TagSnapshot("PM-01.Power", "OK", null, TagQuality.Good, DateTimeOffset.UtcNow));

        vm.RefreshLiveTagsCommand.Execute(null);

        Assert.Empty(vm.TrendValues);
        Assert.Equal("OK", vm.LiveTags.Single(r => r.TagId == "PM-01.Power").ValueText);
    }

    [Fact]
    public void Trend_ring_buffer_is_capped()
    {
        var vm = CreateViewModel();
        var store = _provider.GetRequiredService<ITagStore>();
        vm.SelectedLiveTag = vm.LiveTags.Single(r => r.TagId == "PM-01.Power");

        var t = DateTimeOffset.UtcNow;
        for (var i = 0; i < 250; i++)
        {
            store.Publish(new TagSnapshot("PM-01.Power", i * 1.0, "dBm", TagQuality.Good, t.AddSeconds(i)));
            vm.RefreshLiveTagsCommand.Execute(null);
        }

        Assert.Equal(240, vm.TrendValues.Count);
        Assert.Equal(10, vm.TrendValues[0]);
        Assert.Equal(249, vm.TrendValues[^1]);
    }

    [Fact]
    public void Switching_selection_reloads_that_tags_history()
    {
        var vm = CreateViewModel();
        var store = _provider.GetRequiredService<ITagStore>();

        store.Publish(new TagSnapshot("PM-01.Power", 3.5, "dBm", TagQuality.Good, DateTimeOffset.UtcNow));
        var powerRow = vm.LiveTags.Single(r => r.TagId == "PM-01.Power");
        vm.SelectedLiveTag = powerRow;
        vm.RefreshLiveTagsCommand.Execute(null);
        Assert.Single(vm.TrendValues);

        vm.SelectedLiveTag = vm.LiveTags.Single(r => r.TagId == "TLS-01.Output");

        Assert.Equal("TLS-01.Output", vm.TrendTagId);
        Assert.Empty(vm.TrendValues);

        vm.SelectedLiveTag = powerRow;
        Assert.Single(vm.TrendValues);
    }

    [Fact]
    public void Clear_trend_removes_history()
    {
        var vm = CreateViewModel();
        var store = _provider.GetRequiredService<ITagStore>();
        vm.SelectedLiveTag = vm.LiveTags.Single(r => r.TagId == "PM-01.Power");

        store.Publish(new TagSnapshot("PM-01.Power", 3.5, "dBm", TagQuality.Good, DateTimeOffset.UtcNow));
        vm.RefreshLiveTagsCommand.Execute(null);
        Assert.Single(vm.TrendValues);

        vm.ClearTrendCommand.Execute(null);

        Assert.Empty(vm.TrendValues);

        // New fresh sample is recorded again after clear.
        store.Publish(new TagSnapshot("PM-01.Power", 4.5, "dBm", TagQuality.Good, DateTimeOffset.UtcNow.AddSeconds(1)));
        vm.RefreshLiveTagsCommand.Execute(null);
        Assert.Single(vm.TrendValues);
    }

    [Fact]
    public async Task Batch_write_writes_every_writable_row_with_a_value()
    {
        var vm = CreateViewModel();

        foreach (var row in vm.LiveTags.Where(r => r.CanWrite))
        {
            row.WriteValue = "true";
        }

        await vm.WriteAllTagsCommand.ExecuteAsync(null);

        Assert.Contains("Batch write: 1 OK, 0 FAIL", vm.LogText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Batch_write_without_values_logs_hint()
    {
        var vm = CreateViewModel();

        await vm.WriteAllTagsCommand.ExecuteAsync(null);

        Assert.Contains("Batch write: no writable rows with values", vm.LogText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Single_write_uses_selected_row_value()
    {
        var vm = CreateViewModel();
        var row = vm.LiveTags.Single(r => r.TagId == "TLS-01.Output");
        row.WriteValue = "false";
        vm.SelectedLiveTag = row;

        await vm.WriteSelectedTagCommand.ExecuteAsync(null);

        Assert.Contains("Tag write OK: TLS-01.Output=false", vm.LogText, StringComparison.Ordinal);
    }
}
