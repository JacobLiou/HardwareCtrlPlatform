using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Station.Session;

/// <summary>Outbound upload options, bound from the <c>Upload</c> config section.</summary>
public sealed class SessionUploadOptions
{
    /// <summary>Master switch. When false the dispatcher stays idle (sessions keep pending locally).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Seconds between automatic upload passes.</summary>
    public int IntervalSeconds { get; set; } = 30;

    /// <summary>Bounded attempts per session per pass (failures stay pending for the next pass = 补传).</summary>
    public int MaxAttemptsPerSession { get; set; } = 3;

    public int RetryDelaySeconds { get; set; } = 2;

    /// <summary>Per-attempt gateway timeout.</summary>
    public int TimeoutSeconds { get; set; } = 10;

    /// <summary>File gateway destination; default <c>{AppContext.BaseDirectory}/uploads</c>.</summary>
    public string? DestinationDirectory { get; set; }
}

public sealed class SessionUploadedEventArgs : EventArgs
{
    public required Guid SessionId { get; init; }

    public bool Success { get; init; }

    /// <summary>Gateway attempts used in this pass (bounded by MaxAttemptsPerSession).</summary>
    public int Attempts { get; init; }

    public string? Message { get; init; }
}

/// <summary>
/// Background dispatcher: pending sessions → <see cref="IUploadGateway"/> → mark uploaded.
/// BCL-only bounded retry (no Polly — a real MES adapter can bring its own policy later);
/// sessions that fail a whole pass simply stay pending and are retransmitted on the next pass.
/// </summary>
public sealed class SessionUploadDispatcher(
    ISessionStore store,
    IUploadGateway gateway,
    IOptions<SessionUploadOptions> options,
    ILogger<SessionUploadDispatcher> logger) : BackgroundService
{
    private readonly SessionUploadOptions _options = options.Value;

    /// <summary>Raised after each per-session upload outcome (success or exhausted pass).</summary>
    public event EventHandler<SessionUploadedEventArgs>? SessionUploaded;

    /// <summary>Sessions still awaiting upload after the last pass (or initially).</summary>
    public int PendingCount { get; private set; }

    /// <summary>Uploads every pending session once (also used by the background loop / manual trigger).</summary>
    public async Task<int> UploadPendingAsync(CancellationToken cancellationToken = default)
    {
        var pending = await store.ListPendingAsync(cancellationToken).ConfigureAwait(false);
        PendingCount = pending.Count;
        if (pending.Count == 0)
        {
            return 0;
        }

        var uploaded = 0;
        foreach (var item in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var json = await store.TryReadPendingAsync(item.SessionId, cancellationToken).ConfigureAwait(false);
            if (json is null)
            {
                // Already uploaded/moved between list and read — not an error.
                PendingCount = Math.Max(0, PendingCount - 1);
                continue;
            }

            var attempts = await TryUploadWithRetryAsync(
                new SessionUploadPayload(item.SessionId, json), cancellationToken).ConfigureAwait(false);

            if (attempts.Success)
            {
                await store.TryMarkUploadedAsync(item.SessionId, cancellationToken).ConfigureAwait(false);
                uploaded++;
                PendingCount = Math.Max(0, PendingCount - 1);
                logger.LogInformation("Session {SessionId} uploaded via {Gateway} ({Attempts} attempt(s))",
                    item.SessionId, gateway.Name, attempts.Attempts);
                SessionUploaded?.Invoke(this, new SessionUploadedEventArgs
                {
                    SessionId = item.SessionId,
                    Success = true,
                    Attempts = attempts.Attempts,
                    Message = gateway.Name
                });
            }
            else
            {
                // Stays pending: retransmitted on the next pass (补传).
                logger.LogWarning("Session {SessionId} upload failed after {Attempts} attempt(s): {Message} — stays pending",
                    item.SessionId, attempts.Attempts, attempts.Message);
                SessionUploaded?.Invoke(this, new SessionUploadedEventArgs
                {
                    SessionId = item.SessionId,
                    Success = false,
                    Attempts = attempts.Attempts,
                    Message = attempts.Message
                });
            }
        }

        return uploaded;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            logger.LogInformation("Session upload disabled (Upload:Enabled=false); sessions stay local.");
            return;
        }

        var interval = TimeSpan.FromSeconds(Math.Max(1, _options.IntervalSeconds));
        logger.LogInformation("Session upload running: gateway={Gateway} interval={Interval}s",
            gateway.Name, _options.IntervalSeconds);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await UploadPendingAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // A broken pass must never kill the host; next pass retries.
                logger.LogWarning(ex, "Session upload pass failed.");
            }

            try
            {
                await Task.Delay(interval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private async Task<(bool Success, int Attempts, string? Message)> TryUploadWithRetryAsync(
        SessionUploadPayload payload, CancellationToken cancellationToken)
    {
        var maxAttempts = Math.Max(1, _options.MaxAttemptsPerSession);
        var timeout = TimeSpan.FromSeconds(Math.Max(1, _options.TimeoutSeconds));
        var retryDelay = TimeSpan.FromSeconds(Math.Max(0, _options.RetryDelaySeconds));

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(timeout);

                var result = await gateway.UploadAsync(payload, timeoutCts.Token).ConfigureAwait(false);
                if (result.Success)
                {
                    return (true, attempt, result.Message);
                }

                if (attempt >= maxAttempts)
                {
                    return (false, attempt, result.Message);
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                if (attempt >= maxAttempts)
                {
                    return (false, attempt, $"gateway timeout after {timeout.TotalSeconds:0}s");
                }
            }
            catch (Exception ex)
            {
                if (attempt >= maxAttempts)
                {
                    return (false, attempt, ex.Message);
                }
            }

            if (retryDelay > TimeSpan.Zero && attempt < maxAttempts)
            {
                try
                {
                    await Task.Delay(retryDelay, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
            }
        }

        return (false, maxAttempts, "unreachable");
    }
}
