using Device.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Device.Hosting.Tests;

public sealed class DevicePlatformValidationTests
{
    [Fact]
    public void Complete_config_returns_no_errors()
    {
        var configuration = Build(new Dictionary<string, string?>
        {
            ["Devices:Entries:0:DeviceId"] = "PM-01",
            ["Devices:Entries:0:DeviceType"] = "OpticalPowerMeter",
            ["Devices:Entries:0:Provider"] = "Simulator",
            ["Devices:Entries:0:DriverName"] = "SimulatedPowerMeter",
            ["Tags:Entries:0:TagId"] = "PM-01.Power",
            ["Tags:Entries:0:DeviceId"] = "PM-01",
            ["Tags:Entries:0:Access"] = "Read",
            ["Tags:Entries:0:Capability"] = "IOpticalPowerMeter",
            ["Tags:Entries:0:Operation"] = "ReadPower"
        });

        Assert.Empty(DevicePlatformValidation.Validate(configuration));
    }

    [Fact]
    public void Missing_sections_are_tolerated()
    {
        Assert.Empty(DevicePlatformValidation.Validate(Build(new Dictionary<string, string?>())));
    }

    [Fact]
    public void Tag_referencing_unknown_device_is_reported()
    {
        var configuration = Build(new Dictionary<string, string?>
        {
            ["Devices:Entries:0:DeviceId"] = "PM-01",
            ["Devices:Entries:0:DeviceType"] = "OpticalPowerMeter",
            ["Devices:Entries:0:Provider"] = "Simulator",
            ["Devices:Entries:0:DriverName"] = "SimulatedPowerMeter",
            ["Tags:Entries:0:TagId"] = "PM-99.Power",
            ["Tags:Entries:0:DeviceId"] = "PM-99",
            ["Tags:Entries:0:Access"] = "Read",
            ["Tags:Entries:0:Capability"] = "IOpticalPowerMeter",
            ["Tags:Entries:0:Operation"] = "ReadPower"
        });

        var error = Assert.Single(DevicePlatformValidation.Validate(configuration));
        Assert.Contains("PM-99", error, StringComparison.Ordinal);
        Assert.Contains("unknown DeviceId", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Duplicate_device_and_tag_ids_are_reported()
    {
        var configuration = Build(new Dictionary<string, string?>
        {
            ["Devices:Entries:0:DeviceId"] = "PM-01",
            ["Devices:Entries:0:DeviceType"] = "OpticalPowerMeter",
            ["Devices:Entries:0:Provider"] = "Simulator",
            ["Devices:Entries:0:DriverName"] = "SimulatedPowerMeter",
            ["Devices:Entries:1:DeviceId"] = "pm-01",
            ["Devices:Entries:1:DeviceType"] = "OpticalPowerMeter",
            ["Devices:Entries:1:Provider"] = "Simulator",
            ["Devices:Entries:1:DriverName"] = "SimulatedPowerMeter",
            ["Tags:Entries:0:TagId"] = "PM-01.Power",
            ["Tags:Entries:0:DeviceId"] = "PM-01",
            ["Tags:Entries:0:Access"] = "Read",
            ["Tags:Entries:0:Capability"] = "IOpticalPowerMeter",
            ["Tags:Entries:0:Operation"] = "ReadPower",
            ["Tags:Entries:1:TagId"] = "PM-01.Power",
            ["Tags:Entries:1:DeviceId"] = "PM-01",
            ["Tags:Entries:1:Access"] = "Read",
            ["Tags:Entries:1:Capability"] = "IOpticalPowerMeter",
            ["Tags:Entries:1:Operation"] = "ReadPower"
        });

        var errors = DevicePlatformValidation.Validate(configuration);
        Assert.Equal(2, errors.Count);
        Assert.Contains(errors, e => e.Contains("duplicate DeviceId", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("duplicate TagId", StringComparison.Ordinal));
    }

    [Fact]
    public void Required_field_errors_are_aggregated()
    {
        var configuration = Build(new Dictionary<string, string?>
        {
            ["Devices:Entries:0:DeviceId"] = "",
            ["Devices:Entries:0:DriverName"] = "SimulatedPowerMeter",
            ["Tags:Entries:0:TagId"] = "",
            ["Tags:Entries:0:DeviceId"] = "PM-01",
            ["Tags:Entries:0:Capability"] = "IOpticalPowerMeter"
        });

        var errors = DevicePlatformValidation.Validate(configuration);
        Assert.Equal(2, errors.Count);   // first error per entry: empty DeviceId + empty TagId
        Assert.All(errors, e =>
            Assert.True(
                e.StartsWith("Devices:Entries", StringComparison.Ordinal)
                || e.StartsWith("Tags:Entries", StringComparison.Ordinal),
                $"error does not name its section: {e}"));
    }

    [Fact]
    public void AddDevicePlatform_fails_fast_on_broken_config()
    {
        var configuration = Build(new Dictionary<string, string?>
        {
            ["Tags:Entries:0:TagId"] = "PM-99.Power",
            ["Tags:Entries:0:DeviceId"] = "PM-99",
            ["Tags:Entries:0:Capability"] = "IOpticalPowerMeter",
            ["Tags:Entries:0:Operation"] = "ReadPower"
        });

        var ex = Assert.Throws<InvalidOperationException>(
            () => new ServiceCollection().AddDevicePlatform(configuration));
        Assert.Contains("unknown DeviceId 'PM-99'", ex.Message, StringComparison.Ordinal);
    }

    private static IConfiguration Build(Dictionary<string, string?> settings) =>
        new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
}
