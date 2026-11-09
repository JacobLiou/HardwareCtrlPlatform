using Microsoft.Extensions.Configuration;
using Station.App;

namespace Station.App.Tests;

/// <summary>P11: aggregated startup validation reports every cross-section error at once.</summary>
public sealed class StartupConfigValidationTests
{
    [Fact]
    public void Complete_config_returns_no_errors()
    {
        Assert.Empty(StartupConfigValidation.Validate(Build(CompleteConfig())));
    }

    [Fact]
    public void Errors_across_all_sections_are_reported_together()
    {
        var settings = CompleteConfig();
        settings["Tags:Entries:0:DeviceId"] = "PM-404";        // Tag→Device broken
        settings["Alarms:Entries:0:SourceTagId"] = "PM-99.Power";  // Alarm→Tag broken

        var errors = StartupConfigValidation.Validate(Build(settings));
        Assert.Equal(2, errors.Count);
        Assert.Contains(errors, e => e.Contains("unknown DeviceId 'PM-404'", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("unknown SourceTagId 'PM-99.Power'", StringComparison.Ordinal));
    }

    [Fact]
    public void ToException_lists_every_error()
    {
        var settings = CompleteConfig();
        settings["Tags:Entries:0:DeviceId"] = "PM-404";

        var errors = StartupConfigValidation.Validate(Build(settings));
        var message = StartupConfigValidation.ToException(errors).Message;
        Assert.Contains("1 error(s)", message, StringComparison.Ordinal);
        Assert.Contains("unknown DeviceId 'PM-404'", message, StringComparison.Ordinal);
    }

    private static Dictionary<string, string?> CompleteConfig() => new()
    {
        ["Devices:Entries:0:DeviceId"] = "PM-01",
        ["Devices:Entries:0:DeviceType"] = "OpticalPowerMeter",
        ["Devices:Entries:0:Provider"] = "Simulator",
        ["Devices:Entries:0:DriverName"] = "SimulatedPowerMeter",
        ["Tags:Entries:0:TagId"] = "PM-01.Power",
        ["Tags:Entries:0:DeviceId"] = "PM-01",
        ["Tags:Entries:0:Access"] = "Read",
        ["Tags:Entries:0:Capability"] = "IOpticalPowerMeter",
        ["Tags:Entries:0:Operation"] = "ReadPower",
        ["Alarms:Entries:0:AlarmId"] = "PM-01.Power.OutOfRange",
        ["Alarms:Entries:0:SourceTagId"] = "PM-01.Power",
        ["Alarms:Entries:0:Kind"] = "Threshold",
        ["Alarms:Entries:0:Comparator"] = "Outside",
        ["Alarms:Entries:0:Low"] = "-40",
        ["Alarms:Entries:0:High"] = "0"
    };

    private static IConfiguration Build(Dictionary<string, string?> settings) =>
        new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
}
