using Device.Contracts.Tags;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Station.Workflow;

namespace Station.Alarms;

public static class AlarmServiceCollectionExtensions
{
    /// <summary>
    /// Registers the alarm engine from the <c>Alarms</c> config section (rules are validated
    /// fail-fast at first resolution) plus a <c>NoActiveAlarms</c> workflow interlock, so any
    /// station's Start is rejected while blocking alarms are active.
    /// </summary>
    public static IServiceCollection AddAlarmPlatform(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var errors = AlarmPlatformValidation.Validate(configuration);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                $"Alarms configuration invalid ({errors.Count} error(s)):\n- " + string.Join("\n- ", errors));
        }

        services.Configure<AlarmPlatformOptions>(configuration.GetSection(AlarmPlatformOptions.SectionName));
        services.TryAddSingleton<IAlarmHistoryStore>(sp =>
        {
            var history = sp.GetRequiredService<IOptions<AlarmPlatformOptions>>().Value.History;
            var store = new JsonlAlarmHistoryStore(history);
            store.LoadRecentHistory();
            return store;
        });
        // Build engine + recorder together. Resolving AlarmHistoryRecorder from the IAlarmEngine
        // factory deadlocks: the recorder constructor asks for IAlarmEngine again, and the
        // re-entrant factory never returns (WPF startup then never reaches MainWindow.Show).
        services.TryAddSingleton(sp =>
        {
            var store = sp.GetRequiredService<IAlarmHistoryStore>();
            var options = sp.GetRequiredService<IOptions<AlarmPlatformOptions>>().Value;
            var tagStore = sp.GetRequiredService<ITagStore>();
            var engine = new AlarmEngine(
                tagStore,
                options.ToDefinitions(),
                sp.GetService<ILogger<AlarmEngine>>(),
                evaluateExisting: false);
            var recorder = new AlarmHistoryRecorder(
                engine,
                store,
                sp.GetService<ILogger<AlarmHistoryRecorder>>());
            engine.EvaluateExisting();
            return new AlarmPlatformRuntime(engine, recorder);
        });
        services.TryAddSingleton<IAlarmEngine>(sp => sp.GetRequiredService<AlarmPlatformRuntime>().Engine);
        services.TryAddSingleton(sp => sp.GetRequiredService<AlarmPlatformRuntime>().Recorder);
        services.AddSingleton<IWorkflowInterlock, NoActiveAlarmsInterlock>();
        return services;
    }
}

/// <summary>Engine and history recorder created as one graph so startup sweeps are recorded.</summary>
internal sealed record AlarmPlatformRuntime(AlarmEngine Engine, AlarmHistoryRecorder Recorder);
