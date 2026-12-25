using System.IO;
using Device.Contracts.Tags;
using Device.DriverHost;
using Device.Integration.Plugin;
using Device.Plugin.Runtime;
using Station.Alarms;
using Microsoft.Extensions.Configuration;

namespace Station.App.Plugin;

public sealed class PluginRuntimeHost : IAsyncDisposable
{
    private readonly IConfiguration _configuration;
    private readonly PluginTagBridgeOptions _tagOptions;
    private DriverHostSupervisor? _supervisor;
    private string? _driverIdOverride;
    private string? _driverVersionOverride;
    private string? _instanceIdOverride;

    public PluginRuntimeHost(IConfiguration configuration, ITagStore? tagStore = null, IAlarmEngine? alarmEngine = null)
    {
        _configuration = configuration;
        _tagOptions = PluginTagBridgeConfiguration.Read(configuration);
        TagBridge = new GenericTagBridge(_tagOptions, tagStore);
        AlarmEngine = alarmEngine;
    }

    public GenericTagBridge TagBridge { get; }
    public IAlarmEngine? AlarmEngine { get; }
    public InMemoryControlOperationAuditor Auditor { get; } = new();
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
        catalog.Scan(packageRoot, PackageTrustConfiguration.Create(_configuration));
        var package = SelectPackage(catalog);
        var instances = new DeviceInstanceRegistry(catalog);
        var instanceId = _instanceIdOverride ?? _configuration["Plugin:InstanceId"] ?? DefaultInstancesFor(package.DriverId)[0];
        Instance = instances.Register(new DeviceInstanceDefinition(
            instanceId,
            package.DriverId,
            package.DriverVersion,
            ResourceKey: _configuration["Plugin:ResourceKey"]));

        var scheduler = new ResourceScheduler();
        Invoker = new GenericInvoker(instances, scheduler, Auditor);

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

    public IReadOnlyList<DriverPackageInfo> DiscoverDrivers()
    {
        var catalog = new DriverPackageCatalog();
        catalog.Scan(ResolvePackageRoot(), PackageTrustConfiguration.Create(_configuration));
        return catalog.Packages;
    }

    public async Task SelectDriverAsync(
        string driverId,
        string driverVersion,
        string? instanceId = null,
        CancellationToken cancellationToken = default)
    {
        await StopAsync();
        _driverIdOverride = driverId;
        _driverVersionOverride = driverVersion;
        _instanceIdOverride = instanceId ?? DefaultInstancesFor(driverId)[0];
        await StartAsync(cancellationToken);
    }

    public IReadOnlyList<string> DefaultInstancesFor(string driverId) => driverId.ToLowerInvariant() switch
    {
        "simulator.laser-source" => ["TLS-01"],
        "simulator.optical-switch" => ["OSW-01"],
        "native.inline-power-meter" => ["NATIVE-PM-01"],
        "udl.optical" => ["PM-UDL", "TLS-UDL", "OSW-UDL"],
        _ => ["PM-01"]
    };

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
        var driverId = _driverIdOverride ?? _configuration["Plugin:DriverId"];
        var driverVersion = _driverVersionOverride ?? _configuration["Plugin:DriverVersion"];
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
