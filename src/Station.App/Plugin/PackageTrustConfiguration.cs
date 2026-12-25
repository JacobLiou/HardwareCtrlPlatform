using Microsoft.Extensions.Configuration;
using Station.Security;

namespace Station.App.Plugin;

public static class PackageTrustConfiguration
{
    public static DriverPackageTrustPolicy Create(IConfiguration configuration) =>
        new(CreateOptions(configuration));

    public static StationBundleTrustPolicy CreateBundlePolicy(IConfiguration configuration) =>
        new(CreateOptions(configuration));

    private static PackageTrustOptions CreateOptions(IConfiguration configuration)
    {
        var modeText = configuration["PackageTrust:Mode"] ?? "Disabled";
        if (!Enum.TryParse<PackageTrustMode>(modeText, ignoreCase: true, out var mode))
        {
            throw new InvalidOperationException($"Unknown PackageTrust:Mode '{modeText}'. Expected Disabled, AllowList or RequireSignature.");
        }

        var allowed = configuration.GetSection("PackageTrust:AllowedSha256")
            .GetChildren()
            .ToDictionary(
                section => section.Key,
                section => (IReadOnlyCollection<string>)section.GetChildren().Select(child => child.Value ?? string.Empty).ToArray(),
                StringComparer.OrdinalIgnoreCase);
        var publicKeys = configuration.GetSection("PackageTrust:TrustedPublicKeys")
            .GetChildren()
            .ToDictionary(section => section.Key, section => section.Value ?? string.Empty, StringComparer.OrdinalIgnoreCase);
        return new PackageTrustOptions(mode, allowed, publicKeys);
    }
}
