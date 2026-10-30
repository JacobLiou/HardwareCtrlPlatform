using Microsoft.Extensions.Options;

namespace Station.Session;

/// <summary>Payload handed to <see cref="IUploadGateway"/>: the persisted session JSON plus its id.</summary>
public sealed record SessionUploadPayload(Guid SessionId, string Json);

/// <summary>Result of one gateway upload attempt.</summary>
public sealed record UploadResult(bool Success, string? Message = null)
{
    public static UploadResult Ok() => new(true);

    public static UploadResult Fail(string message) => new(false, message);
}

/// <summary>
/// Outbound integration point (MES / TAS / file drop). Implementations must be
/// <b>idempotent keyed by <see cref="SessionUploadPayload.SessionId"/></b>: the dispatcher may
/// re-send a session after a crash between upload and mark-uploaded, so a duplicate send must
/// not create a duplicate record remotely (upsert / overwrite by SessionId).
/// </summary>
public interface IUploadGateway
{
    string Name { get; }

    Task<UploadResult> UploadAsync(SessionUploadPayload payload, CancellationToken cancellationToken = default);
}

/// <summary>
/// File-drop gateway (the "Simulator" of outbound integration): copies session JSON into a
/// destination directory, overwriting by SessionId — a plain, inspectable stand-in for a real
/// MES/TAS adapter. Swap by registering another <see cref="IUploadGateway"/>.
/// </summary>
public sealed class FileUploadGateway(IOptions<SessionUploadOptions> options) : IUploadGateway
{
    private readonly string _destination = options.Value.DestinationDirectory is { Length: > 0 } dir
        ? dir
        : Path.Combine(AppContext.BaseDirectory, "uploads");

    public string Name => "File";

    public async Task<UploadResult> UploadAsync(SessionUploadPayload payload, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            Directory.CreateDirectory(_destination);
            var target = Path.Combine(_destination, $"{payload.SessionId}.json");
            await File.WriteAllTextAsync(target, payload.Json, cancellationToken).ConfigureAwait(false);
            return UploadResult.Ok();
        }
        catch (Exception ex)
        {
            return UploadResult.Fail(ex.Message);
        }
    }
}
