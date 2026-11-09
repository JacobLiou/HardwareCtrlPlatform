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
        services.TryAddSingleton<IAlarmEngine>(sp =>
        {
            // Recorder first: it must subscribe before the engine's initial tag sweep,
            // so startup-triggered alarms land in history too.
            _ = sp.GetRequiredService<AlarmHistoryRecorder>();
            var options = sp.GetRequiredService<IOptions<AlarmPlatformOptions>>().Value;
            var tagStore = sp.GetRequiredService<Device.Contracts.Tags.ITagStore>();
            return new AlarmEngine(tagStore, options.ToDefinitions(), sp.GetService<ILogger<AlarmEngine>>());
        });
        services.AddSingleton<AlarmHistoryRecorder>();
        services.TryAddSingleton<IWorkflowInterlock, NoActiveAlarmsInterlock>();
        return services;
    }
}
