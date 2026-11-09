using System.Windows;
using Device.Contracts.Tags;
using Device.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Station.Alarms;
using Station.App.ViewModels;
using Station.App.Workflow;
using Station.Observability;
using Station.Session;
using Station.Workflow;

namespace Station.App;

public partial class App : System.Windows.Application
{
    private IHost? _host;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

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
                services.AddAlarmPlatform(context.Configuration);
                services.AddSingleton<MainViewModel>();
                services.AddSingleton<DeviceDebugViewModel>();
                services.AddSingleton<MainShellViewModel>();
                services.AddSingleton<MainWindow>();
            })
            .Build();

        var lifecycle = _host.Services.GetRequiredService<IDevicePlatformLifecycle>();
        await lifecycle.ConnectAllAsync();

        WireSessionMeasurements(_host.Services);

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

    protected override async void OnExit(ExitEventArgs e)
    {
        if (_host is not null)
        {
            var lifecycle = _host.Services.GetService<IDevicePlatformLifecycle>();
            if (lifecycle is not null)
            {
                await lifecycle.DisconnectAllAsync(forceCloseUdlSession: true);
            }

            await _host.StopAsync(TimeSpan.FromSeconds(2));
            _host.Dispose();
        }

        base.OnExit(e);
    }
}
