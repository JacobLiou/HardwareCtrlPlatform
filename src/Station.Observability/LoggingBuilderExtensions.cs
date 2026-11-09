using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Station.Observability;

public static class LoggingBuilderExtensions
{
    /// <summary>
    /// Adds the station file logger (<c>StationLog</c> section: Enabled / LogDirectory / FilePrefix /
    /// RetentionDays) and binds standard <c>Logging:LogLevel</c> category filtering, so the same
    /// appsettings controls both file output and levels.
    /// </summary>
    public static ILoggingBuilder AddStationFileLogging(this ILoggingBuilder builder, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configuration);

        builder.Services.Configure<StationLogOptions>(configuration.GetSection(StationLogOptions.SectionName));
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<ILoggerProvider, StationFileLoggerProvider>());
        builder.AddConfiguration(configuration.GetSection("Logging"));
        return builder;
    }
}
