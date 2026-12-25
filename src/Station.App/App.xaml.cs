using System.IO;
using System.Windows;
using Device.Contracts.Tags;
using Device.Hosting;
using Device.Integration.Plugin;
using Device.Tags;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Station.Alarms;
using Station.App.Plugin;
using Station.App.Production;
using Station.App.ViewModels;
using Station.Bundle;
using Station.App.Workflow;
using Station.Observability;
using Station.Session;
using Station.Workflow;
using Station.Semantics;
using Station.Security;

namespace Station.App;

public partial class App : System.Windows.Application
{
    private StationSingleInstanceGuard? _singleInstance;
    private IHost? _host;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = StationSingleInstanceGuard.TryAcquire();
        if (_singleInstance is null)
        {
            MessageBox.Show(
                "Another instance of this station is already running. Close it first, then start again.",
                "Station already running",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            Shutdown(-1);
            return;
        }

        try
        {
            await StartupAsync();
        }
        catch (Exception ex)
        {
            HandleFatalStartupError(ex);
        }
    }

    private async Task StartupAsync()
    {
        // Fail fast on broken cross references (Tag→Device, Alarm→Tag) before anything wires up.
        var startupConfig = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .Build();
        var errors = StartupConfigValidation.Validate(startupConfig);
        if (errors.Count > 0)
        {
            MessageBox.Show(
                string.Join(Environment.NewLine, errors),
                "Station configuration invalid — fix appsettings.json and restart",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
            return;
        }

        _host = Host.CreateDefaultBuilder()
            .ConfigureAppConfiguration((_, config) =>
            {
                config.SetBasePath(AppContext.BaseDirectory);
                // Frozen at startup: nothing re-reads changed sections, so reloading would only
                // mislead (validated once above; edit + restart is the supported boundary).
                config.AddJsonFile("appsettings.json", optional: false, reloadOnChange: false);
            })
            .ConfigureLogging((context, logging) =>
            {
                logging.ClearProviders();
                logging.AddDebug();
                logging.AddStationFileLogging(context.Configuration);
                logging.SetMinimumLevel(LogLevel.Information);
            })
            .ConfigureServices((context, services) =>
            {
                services.AddSingleton<IWorkflowInterlock, TagsReadyInterlock>();
                services.AddSingleton<IStationWorkflow, TemplateStationWorkflow>();
                services.AddDevicePlatform(context.Configuration);
                services.AddStationSession(context.Configuration);
                services.AddSessionUpload(context.Configuration);
                services.AddSingleton<ISecurityAuditSink>(sp => new SecurityAuditLog(
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HardwareCtrlPlatform", "security-audit.jsonl")));
                services.AddSingleton<IOperationAuthorizer>(sp =>
                {
                    var role = Enum.TryParse<OperatorRole>(context.Configuration["Security:DefaultRole"], true, out var parsed)
                        ? parsed
                        : OperatorRole.Operator;
                    return new OperationAuthorizationPolicy(
                        sp.GetRequiredService<ISecurityAuditSink>(),
                        new OperatorIdentity(
                            context.Configuration["Security:Subject"] ?? "local-operator",
                            context.Configuration["Security:DisplayName"] ?? "Local Operator",
                            role));
                });
                services.AddSingleton(sp =>
                {
                    var allowed = context.Configuration.GetSection("Secrets:AllowedInstances")
                        .GetChildren()
                        .ToDictionary(
                            section => section.Key,
                            section => (IReadOnlyCollection<string>)section.GetChildren().Select(child => child.Value ?? string.Empty).ToArray(),
                            StringComparer.OrdinalIgnoreCase);
                    return new SecretAccessPolicy(allowed);
                });
                services.AddSingleton<ISecretStore>(sp => new DpapiSecretStore(
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HardwareCtrlPlatform", "secrets")));
                services.AddSingleton<ISecretAccessAuditSink>(sp => new SecretAccessAuditLog(
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HardwareCtrlPlatform", "secret-audit.jsonl")));
                services.AddSingleton<ISecretResolver>(sp => new SecretRefResolver(
                    sp.GetRequiredService<ISecretStore>(),
                    sp.GetRequiredService<SecretAccessPolicy>(),
                    sp.GetRequiredService<ISecretAccessAuditSink>()));
                services.AddSingleton<SecretAdministrationService>();
                services.AddAlarmPlatform(context.Configuration);
                services.AddSingleton(sp => new TagPollingExclusions(
                    sp.GetRequiredService<PluginRuntimeHost>().SupersededLegacyTagIds));
                services.AddSingleton<PluginRuntimeHost>();
                services.AddSingleton<TagWriter>();
                services.Replace(ServiceDescriptor.Singleton<ITagWriter>(sp =>
                    new CompositeTagWriter(
                        sp.GetRequiredService<TagWriter>(),
                        sp.GetRequiredService<PluginRuntimeHost>().TagBridge)));
                services.AddSingleton<PluginDebugViewModel>();
                services.AddSingleton<MainViewModel>();
                services.AddSingleton<DeviceDebugViewModel>();
                services.AddSingleton<SessionHistoryViewModel>();
                services.AddSingleton(sp => SemanticProfileCatalog.CreateDefault(
                    sp.GetRequiredService<ProductionDriverHostManager>().ResolveContract));
                services.AddSingleton(sp => new StationBundleFileStore(
                    Path.Combine(AppContext.BaseDirectory, "bundles"),
                    sp.GetService<SemanticProfileRegistry>(),
                    PackageTrustConfiguration.CreateBundlePolicy(context.Configuration)));
                services.AddSingleton<IStationBundleStore>(sp => sp.GetRequiredService<StationBundleFileStore>());
                services.AddSingleton<ProductionDriverHostManager>();
                services.AddSingleton<IProductionDriverEndpoints>(sp => sp.GetRequiredService<ProductionDriverHostManager>());
                services.AddSingleton(sp => new ProductionStationViewModel(
                    sp.GetRequiredService<IStationBundleStore>(),
                    sp.GetRequiredService<IProductionDriverEndpoints>(),
                    sp.GetRequiredService<IAlarmEngine>(),
                    sp.GetRequiredService<ISessionStore>(),
                    sp.GetRequiredService<IOptions<SessionOptions>>(),
                    (driverId, version) => sp.GetRequiredService<ProductionDriverHostManager>().ResolveContract(driverId, version),
                    Path.Combine(AppContext.BaseDirectory, "station-bundle.json"),
                    sp.GetService<SessionHistoryViewModel>(),
                    sp.GetService<IOperationAuthorizer>(),
                    sp.GetService<ISecretResolver>()));
                services.AddSingleton(sp => new StationStudioViewModel(
                    sp.GetRequiredService<IStationBundleStore>(),
                    sp.GetRequiredService<ProductionStationViewModel>(),
                    (driverId, version) => sp.GetRequiredService<ProductionDriverHostManager>().ResolveContract(driverId, version),
                    Path.Combine(AppContext.BaseDirectory, "station-bundle.json"),
                    authorization: sp.GetService<IOperationAuthorizer>()));
                services.AddSingleton(sp => new MainShellViewModel(
                    sp.GetRequiredService<MainViewModel>(),
                    sp.GetRequiredService<DeviceDebugViewModel>(),
                    sp.GetRequiredService<SessionHistoryViewModel>(),
                    sp.GetRequiredService<PluginDebugViewModel>(),
                    sp.GetRequiredService<ProductionStationViewModel>(),
                    sp.GetRequiredService<StationStudioViewModel>()));
                services.AddSingleton<MainWindow>();
            })
            .Build();

        var lifecycle = _host.Services.GetRequiredService<IDevicePlatformLifecycle>();
        await lifecycle.ConnectAllAsync();

        WireSessionMeasurements(_host.Services);

        // Hosted services (tag poller, alarm history recorder, session upload dispatcher,
        // legacy session import) only run once the host is started — without this the
        // automatic upload passes never fire and only the manual trigger works.
        await _host.StartAsync();
        await _host.Services.GetRequiredService<PluginRuntimeHost>().StartAsync();
        await _host.Services.GetRequiredService<ProductionStationViewModel>().InitializeAsync();
        await _host.Services.GetRequiredService<StationStudioViewModel>().InitializeAsync();

        _host.Services.GetRequiredService<ILogger<App>>().LogInformation(
            "Station {DisplayName} v{Version} started — devices: {DeviceCount}",
            _host.Services.GetRequiredService<IConfiguration>()["Station:DisplayName"],
            typeof(App).Assembly.GetName().Version?.ToString(3),
            _host.Services.GetRequiredService<IDeviceRegistrationSummary>().Count);

        var window = _host.Services.GetRequiredService<MainWindow>();
        window.Show();
    }

    /// <summary>Session measurements = Good-quality tag values at run completion (data plane snapshot).</summary>
    private static void WireSessionMeasurements(IServiceProvider services)
    {
        var recorder = services.GetRequiredService<SessionRecorder>();
        if (services.GetService<ITagStore>() is not { } tagStore)
        {
            return;
        }

        recorder.MeasurementsProvider = () => tagStore.Snapshot()
            .Where(t => t.Quality == TagQuality.Good)
            .ToDictionary(t => t.TagId, t => t.Value);
    }

    /// <summary>
    /// Startup failures (e.g. a device refusing to connect) surface as an error dialog + log entry
    /// instead of an async-void crash taking the process down with no field-visible reason.
    /// </summary>
    private void HandleFatalStartupError(Exception ex)
    {
        // Log first: the file logger flushes per line, and the modal dialog below blocks anyway.
        try
        {
            _host?.Services.GetService<ILogger<App>>()?.LogCritical(ex, "Station startup failed");
        }
        catch
        {
            // Never let logging mask the original failure.
        }

        MessageBox.Show(
            $"{ex.Message}{Environment.NewLine}{Environment.NewLine}See the 'logs' directory for details.",
            "Station startup failed",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        Shutdown(-1);
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        if (_host is not null)
        {
            try
            {
                await _host.Services.GetRequiredService<ProductionDriverHostManager>().StopAsync();
                await _host.Services.GetRequiredService<PluginRuntimeHost>().StopAsync();
                var lifecycle = _host.Services.GetService<IDevicePlatformLifecycle>();
                if (lifecycle is not null)
                {
                    await lifecycle.DisconnectAllAsync(forceCloseUdlSession: true);
                }

                await _host.StopAsync(TimeSpan.FromSeconds(2));
            }
            catch (Exception ex)
            {
                // Best effort during shutdown — never crash the process on the way out.
                try
                {
                    _host.Services.GetService<ILogger<App>>()?.LogError(ex, "Error during station shutdown");
                }
                catch
                {
                    // Ignore — exiting anyway.
                }
            }
            finally
            {
                _host.Dispose();
            }
        }

        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
