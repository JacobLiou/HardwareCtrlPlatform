using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Station.Alarms;

namespace Station.Alarms.Tests;

public sealed class AlarmPlatformValidationTests
{
    [Fact]
    public void Complete_config_returns_no_errors()
    {
        var configuration = Build(new Dictionary<string, string?>
        {
            ["Tags:Entries:0:TagId"] = "PM-01.Power",
            ["Tags:Entries:0:DeviceId"] = "PM-01",
            ["Tags:Entries:0:Capability"] = "IOpticalPowerMeter",
            ["Tags:Entries:0:Operation"] = "ReadPower",
            ["Alarms:Entries:0:AlarmId"] = "PM-01.Power.OutOfRange",
            ["Alarms:Entries:0:SourceTagId"] = "PM-01.Power",
            ["Alarms:Entries:0:Kind"] = "Threshold",
            ["Alarms:Entries:0:Comparator"] = "Outside",
            ["Alarms:Entries:0:Low"] = "-40",
            ["Alarms:Entries:0:High"] = "0"
        });

        Assert.Empty(AlarmPlatformValidation.Validate(configuration));
    }

    [Fact]
    public void Alarm_referencing_unknown_tag_is_reported()
    {
        var configuration = Build(new Dictionary<string, string?>
        {
            ["Tags:Entries:0:TagId"] = "PM-01.Power",
            ["Tags:Entries:0:DeviceId"] = "PM-01",
            ["Tags:Entries:0:Capability"] = "IOpticalPowerMeter",
            ["Tags:Entries:0:Operation"] = "ReadPower",
            ["Alarms:Entries:0:AlarmId"] = "A1",
            ["Alarms:Entries:0:SourceTagId"] = "PM-99.Power",
            ["Alarms:Entries:0:Kind"] = "Quality"
        });

        var error = Assert.Single(AlarmPlatformValidation.Validate(configuration));
        Assert.Contains("'A1'", error, StringComparison.Ordinal);
        Assert.Contains("unknown SourceTagId 'PM-99.Power'", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Rule_errors_and_cross_reference_errors_are_aggregated()
    {
        var configuration = Build(new Dictionary<string, string?>
        {
            ["Tags:Entries:0:TagId"] = "PM-01.Power",
            ["Tags:Entries:0:DeviceId"] = "PM-01",
            ["Tags:Entries:0:Capability"] = "IOpticalPowerMeter",
            ["Tags:Entries:0:Operation"] = "ReadPower",
            ["Alarms:Entries:0:AlarmId"] = "A1",
            ["Alarms:Entries:0:SourceTagId"] = "PM-404.Power",
            ["Alarms:Entries:0:Kind"] = "Threshold",
            ["Alarms:Entries:0:Comparator"] = "Outside",   // missing Low/High
            ["Alarms:Entries:1:SourceTagId"] = "PM-01.Power",
            ["Alarms:Entries:1:Kind"] = "Quality"
        });

        var errors = AlarmPlatformValidation.Validate(configuration);
        Assert.Equal(3, errors.Count);   // A1 missing bound (first error per entry) + A1 unknown tag + entry1 missing AlarmId
        Assert.Contains(errors, e => e.Contains("requires Low", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("unknown SourceTagId 'PM-404.Power'", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("AlarmId is required", StringComparison.Ordinal));
    }

    [Fact]
    public void AddAlarmPlatform_fails_fast_on_broken_config()
    {
        var configuration = Build(new Dictionary<string, string?>
        {
            ["Alarms:Entries:0:AlarmId"] = "A1",
            ["Alarms:Entries:0:SourceTagId"] = "Missing.Tag",
            ["Alarms:Entries:0:Kind"] = "Quality"
        });

        var services = new ServiceCollection();
        var ex = Assert.Throws<InvalidOperationException>(() => services.AddAlarmPlatform(configuration));
        Assert.Contains("unknown SourceTagId 'Missing.Tag'", ex.Message, StringComparison.Ordinal);
    }

    private static IConfiguration Build(Dictionary<string, string?> settings) =>
        new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
}
