using System.IO;
using Device.Contracts.Tags;
using Device.DriverHost;
using Device.Integration.Plugin;
using Device.Plugin.Runtime;
using Microsoft.Extensions.Configuration;

namespace Station.App.Plugin;

public sealed class PluginRuntimeHost : IAsyncDisposable
{
    private readonly IConfiguration _configuration;
    private readonly PluginTagBridgeOptions _tagOptions;
    private DriverHostSupervisor? _supervisor;

    public PluginRuntimeHost(IConfiguration configuration, ITagStore? tagStore = null)
    {
        _configuration = configuration;
        _tagOptions = PluginTagBridgeConfiguration.Read(configuration);
        TagBridge = new GenericTagBridge(_tagOptions, tagStore);
    }

    public GenericTagBridge TagBridge { get; }
    public IReadOnlyCollection<string> SupersededLegacyTagIds => _tagOptions.SupersededLegacyTagIds;

    public DeviceInstance? Instance { get; private set; }
    public GenericInvoker? Invoker { get; private set; }
    public RemoteDriverEndpoint? Endpoint { get; private set; }
    public int? ProcessId => _supervisor?.ProcessId;
    public string? LastHeartbeatError => Endpoint?.LastTransportError;
    public DateTimeOffset? LastHeartbeatUtc => Endpoint?.LastHeartbeatUtc;
    public int DebugTimeoutMs => GetInt("Plugin:DebugTimeoutMs", 5000);

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (Endpoint is not null)
        {
            return;
        }

        var packageRoot = ResolvePackageRoot();
        var catalog = new DriverPackageCatalog();
        catalog.Scan(packageRoot);
        var package = SelectPackage(catalog);
        var instances = new DeviceInstanceRegistry(catalog);
        var instanceId = _configuration["Plugin:InstanceId"] ?? "PM-01";
        Instance = instances.Register(new DeviceInstanceDefinition(
            instanceId,
            package.DriverId,
            package.DriverVersion,
            ResourceKey: _configuration["Plugin:ResourceKey"]));

        var scheduler = new ResourceScheduler();
        var auditor = new InMemoryControlOperationAuditor();
        Invoker = new GenericInvoker(instances, scheduler, auditor);

        var pipeName = $"station-plugin-{Guid.NewGuid():N}";
        var entryPoint = ResolveEntryPoint(package);
        _supervisor = new DriverHostSupervisor(new DriverHostStartInfo(
            entryPoint,
            $"--pipe \"{pipeName}\" --manifest \"{package.ManifestPath}\"",
            pipeName,
            package.DriverId,
            package.DriverVersion,
            Path.GetDirectoryName(entryPoint)!,
            package.ContractVersion,
            StartupTimeout: TimeSpan.FromMilliseconds(GetInt("Plugin:StartupTimeoutMs", 5000)),
            ConnectionTimeout: TimeSpan.FromMilliseconds(GetInt("Plugin:ConnectionTimeoutMs", 300)),
            HeartbeatInterval: TimeSpan.FromMilliseconds(GetInt("Plugin:HeartbeatIntervalMs", 200))));
        Endpoint = await _supervisor.StartAsync(cancellationToken);
        TagBridge.Attach(Instance!, Invoker!, Endpoint);
        await TagBridge.StartAsync(cancellationToken);
    }

    public async Task StopAsync()
    {
        if (_supervisor is not null)
        {
            try
            {
                await TagBridge.StopAsync();
            }
            finally
            {
                await _supervisor.StopAsync();
                _supervisor = null;
                Endpoint = null;
            }
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    private static string ResolveEntryPoint(DriverPackageInfo package)
    {
        var fileName = package.Contract.Manifest.EntryPoint + ".exe";
        var candidates = new[]
        {
            Path.Combine(package.PackageDirectory, fileName),
            Path.Combine(AppContext.BaseDirectory, fileName),
            Path.Combine(package.PackageDirectory, "bin", "Debug", "net8.0", fileName),
            Path.Combine(package.PackageDirectory, "bin", "Release", "net8.0", fileName)
        };
        return candidates.FirstOrDefault(File.Exists) ??
            throw new FileNotFoundException(
                $"Could not locate driver host entry point '{fileName}' for {package.DriverId}.",
                candidates[0]);
    }

    private DriverPackageInfo SelectPackage(DriverPackageCatalog catalog)
    {
        var driverId = _configuration["Plugin:DriverId"];
        var driverVersion = _configuration["Plugin:DriverVersion"];
        if (!string.IsNullOrWhiteSpace(driverId))
        {
            if (!string.IsNullOrWhiteSpace(driverVersion))
            {
                return catalog.GetRequired(driverId, driverVersion);
            }

            var matches = catalog.Packages
                .Where(package => string.Equals(package.DriverId, driverId, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            return matches.Length == 1
                ? matches[0]
                : throw new InvalidOperationException(
                    $"Plugin:DriverVersion is required when '{driverId}' has {matches.Length} installed versions.");
        }

        if (catalog.Count == 1)
        {
            return catalog.Packages[0];
        }

        if (!string.IsNullOrWhiteSpace(driverVersion))
        {
            return catalog.Packages.First(package => package.DriverVersion == driverVersion);
        }

        throw new InvalidOperationException(
            "Plugin:DriverId must be configured when the package root contains multiple driver packages.");
    }

    private string ResolvePackageRoot()
    {
        var configured = _configuration["Plugin:PackageRoot"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(Path.IsPathRooted(configured)
                ? configured
                : Path.Combine(AppContext.BaseDirectory, configured));
        }

        var local = Path.Combine(AppContext.BaseDirectory, "drivers");
        if (Directory.Exists(local))
        {
            return local;
        }

        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "HardwareCtrlTool.sln")))
            {
                var root = Path.Combine(directory.FullName, "drivers");
                if (Directory.Exists(root))
                {
                    return root;
                }
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException(
            "Could not locate a driver package root. Set Plugin:PackageRoot explicitly.");
    }

    private int GetInt(string key, int fallback) =>
        int.TryParse(_configuration[key], out var value) ? value : fallback;
}
