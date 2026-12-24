using Device.DriverHost;
using Device.DriverHost.TestDriver;
using Device.Plugin.Runtime;

var pipeName = GetArgument(args, "--pipe");
var manifestPath = GetArgument(args, "--manifest");
if (pipeName is null || manifestPath is null)
{
    Console.Error.WriteLine("Usage: --pipe <name> --manifest <path>");
    return 2;
}

try
{
    var contract = DriverContractLoader.Load(manifestPath);
    var package = new DriverPackageInfo(
        contract,
        Path.GetDirectoryName(manifestPath)!,
        manifestPath,
        "test-driver");
    var instance = new DeviceInstance(
        new DeviceInstanceDefinition(
            "PM-01",
            contract.Manifest.DriverId,
            contract.Manifest.DriverVersion),
        package);
    var endpoint = new TestDriverEndpoint();
    using var host = new NamedPipeDriverHost(
        new DriverHostOptions(
            pipeName,
            contract.Manifest.DriverId,
            contract.Manifest.DriverVersion,
            contract.Manifest.ContractVersion),
        endpoint,
        [instance]);
    Console.WriteLine("DRIVER_HOST_READY");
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
