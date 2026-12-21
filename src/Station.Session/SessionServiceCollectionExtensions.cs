using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Station.Session;

public static class SessionServiceCollectionExtensions
{
    /// <summary>
    /// Registers JSON session persistence from the <c>Session</c> config section
    /// (StationId / OperatorId / RecipeName / RecipeVersion / RootDirectory) and a
    /// <see cref="SessionRecorder"/> bound to the single registered <see cref="IStationWorkflow"/>.
    /// </summary>
    public static IServiceCollection AddStationSession(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<SessionOptions>().Bind(configuration.GetSection("Session"));
        // One store instance serves both the write path (save / mark-uploaded) and the
        // read-only history surface (P12 Sessions tab).
        services.TryAddSingleton<JsonSessionStore>();
        services.TryAddSingleton<ISessionStore>(sp => sp.GetRequiredService<JsonSessionStore>());
        services.TryAddSingleton<ISessionHistoryStore>(sp => sp.GetRequiredService<JsonSessionStore>());
        services.AddSingleton<SessionRecorder>();
        return services;
    }

    /// <summary>
    /// Registers outbound upload: <see cref="FileUploadGateway"/> (file-drop stand-in for MES/TAS),
    /// a <see cref="SessionUploadDispatcher"/> hosted service (bounded retry + retransmission of
    /// still-pending sessions), and the concrete dispatcher for UI wiring / manual triggers.
    /// Binds the <c>Upload</c> config section.
    /// </summary>
    public static IServiceCollection AddSessionUpload(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<SessionUploadOptions>().Bind(configuration.GetSection("Upload"));
        services.TryAddSingleton<IUploadGateway, FileUploadGateway>();
        services.AddSingleton<SessionUploadDispatcher>();
        services.AddHostedService(sp => sp.GetRequiredService<SessionUploadDispatcher>());
        return services;
    }
}
