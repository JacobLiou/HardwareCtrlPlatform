using System.Text.Json;
using Device.Driver.Sdk;
using Device.Plugin.Contracts;
using Udl.Optical.Driver;

var pipeName = GetArgument(args, "--pipe");
var manifestPath = GetArgument(args, "--manifest");
if (pipeName is null || manifestPath is null)
{
    Console.Error.WriteLine("Usage: --pipe <name> --manifest <path>");
    return 2;
}

try
{
    var fullManifestPath = Path.GetFullPath(manifestPath);
    var manifest = JsonSerializer.Deserialize<DriverPackageManifest>(
        File.ReadAllText(fullManifestPath), PluginJson.Options) ?? throw new InvalidOperationException("Manifest is empty.");
    var packageRoot = Path.GetDirectoryName(fullManifestPath)!;
    var capabilitiesPath = Path.GetFullPath(Path.Combine(packageRoot, manifest.CapabilitiesFile));
    var rootPrefix = packageRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    if (!capabilitiesPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException("Capabilities file escapes the package directory.");
    }

    var capabilities = JsonSerializer.Deserialize<DriverCapabilityDocument>(
        File.ReadAllText(capabilitiesPath), PluginJson.Options) ?? throw new InvalidOperationException("Capability document is empty.");
    if (manifest.ContractVersion != capabilities.ContractVersion ||
        manifest.DriverId != capabilities.DriverId ||
        manifest.DriverVersion != capabilities.DriverVersion ||
        !PluginContractVersion.IsSupported(manifest.ContractVersion))
    {
        throw new InvalidOperationException("Manifest and capability identity/version mismatch.");
    }

    using var backend = UdlBackendFactory.Create();
    var instances = new[]
    {
        new SdkDriverInstance("PM-UDL", manifest.DriverId, manifest.DriverVersion, "0", DeviceModel: "OpticalPowerMeter"),
        new SdkDriverInstance("TLS-UDL", manifest.DriverId, manifest.DriverVersion, "0", DeviceModel: "LaserSource"),
        new SdkDriverInstance("OSW-UDL", manifest.DriverId, manifest.DriverVersion, "0", DeviceModel: "OpticalSwitch")
    };
    using var host = new SdkNamedPipeDriverHost(
        new SdkDriverHostOptions(pipeName, manifest.DriverId, manifest.DriverVersion, manifest.ContractVersion),
        new UdlOpticalDriver(backend),
        instances);
    Console.WriteLine("UDL_OPTICAL_READY");
    await host.RunAsync();
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex);
    return 1;
}

static string? GetArgument(string[] args, string name)
{
    for (var index = 0; index < args.Length - 1; index++)
    {
        if (string.Equals(args[index], name, StringComparison.OrdinalIgnoreCase))
        {
            return args[index + 1];
        }
    }

    return null;
}
