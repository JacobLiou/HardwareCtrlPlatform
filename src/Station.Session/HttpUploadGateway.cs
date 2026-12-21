using System.Text;
using Microsoft.Extensions.Options;

namespace Station.Session;

/// <summary>Generic HTTP upload gateway options, bound from the <c>Upload:Http</c> config section.</summary>
public sealed class HttpUploadOptions
{
    /// <summary>MES/TAS endpoint URL. Required when <c>Upload:Gateway</c> is <c>Http</c>.</summary>
    public string? Url { get; set; }

    /// <summary>HTTP method. Default POST.</summary>
    public string Method { get; set; } = "POST";

    /// <summary>Extra request headers (auth tokens etc.), sent verbatim.</summary>
    public Dictionary<string, string> Headers { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Response status codes treated as success. Default 200 / 201 / 202 / 204.</summary>
    public int[] SuccessStatusCodes { get; set; } = [200, 201, 202, 204];

    /// <summary>Client-side send/receive timeout in seconds (the dispatcher additionally bounds each attempt via <c>Upload:TimeoutSeconds</c>).</summary>
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>Optional header name carrying the SessionId so the receiving side can deduplicate (idempotency).</summary>
    public string? IdempotencyHeaderName { get; set; }
}

/// <summary>
/// Generic configurable HTTP gateway (real-transport stand-in until the MES contract is pinned):
/// sends the session JSON verbatim — the platform does <b>not</b> invent MES field mappings. When
/// the real interface document exists, either map at the endpoint or implement a dedicated
/// <see cref="IUploadGateway"/> from it. Idempotency stays keyed by SessionId (dispatcher
/// contract); set <see cref="HttpUploadOptions.IdempotencyHeaderName"/> to forward it as a header.
/// BCL only (no Polly) — bounded retry / retransmission stays in <see cref="SessionUploadDispatcher"/>.
/// </summary>
public sealed class HttpUploadGateway : IUploadGateway
{
    private readonly HttpUploadOptions _options;
    private readonly HttpClient _client;

    public HttpUploadGateway(IOptions<HttpUploadOptions> options)
        : this(options.Value, new SocketsHttpHandler())
    {
    }

    internal HttpUploadGateway(HttpUploadOptions options, HttpMessageHandler handler)
    {
        _options = options;
        _client = new HttpClient(handler, disposeHandler: false)
        {
            Timeout = TimeSpan.FromSeconds(Math.Max(1, options.TimeoutSeconds))
        };
    }

    public string Name => "Http";

    public async Task<UploadResult> UploadAsync(SessionUploadPayload payload, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);

        if (string.IsNullOrWhiteSpace(_options.Url))
        {
            return UploadResult.Fail("Upload:Http:Url is not configured.");
        }

        try
        {
            using var request = new HttpRequestMessage(new HttpMethod(_options.Method), _options.Url)
            {
                Content = new StringContent(payload.Json, Encoding.UTF8, "application/json")
            };

            foreach (var header in _options.Headers)
            {
                request.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            if (!string.IsNullOrWhiteSpace(_options.IdempotencyHeaderName))
            {
                request.Headers.TryAddWithoutValidation(_options.IdempotencyHeaderName, payload.SessionId.ToString());
            }

            using var response = await _client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            return _options.SuccessStatusCodes.Contains((int)response.StatusCode)
                ? UploadResult.Ok()
                : UploadResult.Fail($"HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw; // caller-initiated cancel: let the dispatcher see it
        }
        catch (TaskCanceledException)
        {
            // Client timeout while the caller did not cancel — report as a failed attempt.
            return UploadResult.Fail($"HTTP timeout after {_options.TimeoutSeconds:0}s");
        }
        catch (HttpRequestException ex)
        {
            return UploadResult.Fail(ex.Message);
        }
    }
}
