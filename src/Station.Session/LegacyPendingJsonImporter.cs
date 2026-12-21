using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Station.Session;

/// <summary>
/// One-shot startup import of legacy pending JSON sessions (Json store layout) into the
/// SQLite store. Idempotent (already-stored SessionIds are skipped) so it can run on every
/// start; files are only read, never moved or deleted. Import failures never block startup —
/// the database simply continues with its existing content.
/// </summary>
public sealed class LegacyPendingJsonImporter(
    SqliteSessionStore store,
    IOptions<SessionOptions> options,
    ILogger<LegacyPendingJsonImporter>? logger = null) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var configured = options.Value.ImportPendingJsonFrom;
        if (string.IsNullOrWhiteSpace(configured))
        {
            return;
        }

        var directory = Path.IsPathRooted(configured)
            ? configured
            : Path.Combine(AppContext.BaseDirectory, configured);
        if (!Directory.Exists(directory))
        {
            logger?.LogWarning(
                "Session:ImportPendingJsonFrom directory not found — skipping import: {Directory}", directory);
            return;
        }

        try
        {
            var imported = await store.ImportPendingJsonAsync(directory, cancellationToken).ConfigureAwait(false);
            logger?.LogInformation(
                "Imported {Count} legacy pending session(s) from {Directory} into SQLite", imported, directory);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogError(ex, "Legacy pending session import failed (continuing with existing database)");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
