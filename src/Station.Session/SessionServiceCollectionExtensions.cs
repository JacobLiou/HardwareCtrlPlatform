using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Station.Session;

public static class SessionServiceCollectionExtensions
{
    /// <summary>
    /// Registers session persistence from the <c>Session</c> config section
    /// (Store / DatabasePath / ImportPendingJsonFrom / StationId / OperatorId / RecipeName /
    /// RecipeVersion / RootDirectory) and a <see cref="SessionRecorder"/> bound to the single
    /// registered <see cref="IStationWorkflow"/>. Store provider: <c>Json</c> (default) or
    /// <c>Sqlite</c>; unknown values fail fast here (P11 style).
    /// </summary>
    public static IServiceCollection AddStationSession(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<SessionOptions>().Bind(configuration.GetSection("Session"));

        var store = (configuration["Session:Store"] ?? "Json").Trim();
        if (string.Equals(store, "Json", StringComparison.OrdinalIgnoreCase))
        {
            // One store instance serves both the write path (save / mark-uploaded) and the
            // read-only history surface (P12 Sessions tab).
            services.TryAddSingleton<JsonSessionStore>();
            services.TryAddSingleton<ISessionStore>(sp => sp.GetRequiredService<JsonSessionStore>());
            services.TryAddSingleton<ISessionHistoryStore>(sp => sp.GetRequiredService<JsonSessionStore>());
        }
        else if (string.Equals(store, "Sqlite", StringComparison.OrdinalIgnoreCase))
        {
            services.TryAddSingleton<SqliteSessionStore>();
            services.TryAddSingleton<ISessionStore>(sp => sp.GetRequiredService<SqliteSessionStore>());
            services.TryAddSingleton<ISessionHistoryStore>(sp => sp.GetRequiredService<SqliteSessionStore>());
            services.AddHostedService<LegacyPendingJsonImporter>();
        }
        else
        {
            throw new ArgumentException(
                $"Unknown Session:Store '{store}' — expected 'Json' or 'Sqlite'. Fix appsettings.json and restart.");
        }

        services.AddSingleton<SessionRecorder>();
        return services;
    }

    /// <summary>
    /// Registers outbound upload: gateway selected by <c>Upload:Gateway</c> — <c>File</c>
    /// (default, file-drop stand-in for MES/TAS) or <c>Http</c> (generic configurable REST
    /// gateway, binds <c>Upload:Http</c>; URL required) — plus a
    /// <see cref="SessionUploadDispatcher"/> hosted service (bounded retry + retransmission of
    /// still-pending sessions) and the concrete dispatcher for UI wiring / manual triggers.
    /// Binds the <c>Upload</c> config section. Unknown gateway values fail fast here.
    /// </summary>
    public static IServiceCollection AddSessionUpload(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<SessionUploadOptions>().Bind(configuration.GetSection("Upload"));
        services.AddOptions<HttpUploadOptions>().Bind(configuration.GetSection("Upload:Http"));

        var gateway = (configuration["Upload:Gateway"] ?? "File").Trim();
        if (string.Equals(gateway, "File", StringComparison.OrdinalIgnoreCase))
        {
            services.TryAddSingleton<IUploadGateway, FileUploadGateway>();
        }
        else if (string.Equals(gateway, "Http", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(configuration["Upload:Http:Url"]))
            {
                throw new ArgumentException(
                    "Upload:Gateway is 'Http' but Upload:Http:Url is not configured. Fix appsettings.json and restart.");
            }

            services.TryAddSingleton<IUploadGateway, HttpUploadGateway>();
        }
        else
        {
            throw new ArgumentException(
                $"Unknown Upload:Gateway '{gateway}' — expected 'File' or 'Http'. Fix appsettings.json and restart.");
        }

        services.AddSingleton<SessionUploadDispatcher>();
        services.AddHostedService(sp => sp.GetRequiredService<SessionUploadDispatcher>());
        return services;
    }
}
