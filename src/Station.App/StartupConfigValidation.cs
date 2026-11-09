using Device.Hosting;
using Microsoft.Extensions.Configuration;
using Station.Alarms;

namespace Station.App;

/// <summary>
/// Aggregated startup validation across platform config sections (Devices / Tags / Alarms).
/// Runs before the host is built so an invalid station fails fast with every error listed
/// at once, instead of surfacing them one resolution at a time.
/// </summary>
public static class StartupConfigValidation
{
    /// <summary>All configuration errors across sections; empty when the station may start.</summary>
    public static IReadOnlyList<string> Validate(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        return DevicePlatformValidation.Validate(configuration)
            .Concat(AlarmPlatformValidation.Validate(configuration))
            .ToArray();
    }

    public static InvalidOperationException ToException(IReadOnlyList<string> errors) => new(
        $"Station configuration invalid ({errors.Count} error(s)):\n- " + string.Join("\n- ", errors));
}
