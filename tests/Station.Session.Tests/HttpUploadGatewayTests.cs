using System.Net;

namespace Station.Session.Tests;

public sealed class HttpUploadGatewayTests
{
    private sealed class RecordingHandler : HttpMessageHandler
    {
        public string? LastBody { get; private set; }

        public string? LastMethod { get; private set; }

        public string? LastContentType { get; private set; }

        public Uri? LastUri { get; private set; }

        public IReadOnlyDictionary<string, string> LastHeaders { get; private set; } =
            new Dictionary<string, string>();

        public Func<HttpResponseMessage> Respond { get; set; } = () => new HttpResponseMessage(HttpStatusCode.OK);

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            LastMethod = request.Method.Method;
            LastUri = request.RequestUri;
            LastContentType = request.Content?.Headers.ContentType?.ToString();
            LastHeaders = request.Headers.ToDictionary(
                header => header.Key, header => header.Value.First(), StringComparer.OrdinalIgnoreCase);
            return Respond();
        }
    }

    private static (HttpUploadGateway Gateway, RecordingHandler Handler) CreateGateway(
        Action<HttpUploadOptions>? configure = null)
    {
        var options = new HttpUploadOptions { Url = "http://mes.local/api/sessions" };
        configure?.Invoke(options);
        var handler = new RecordingHandler();
        return (new HttpUploadGateway(options, handler), handler);
    }

    private static SessionUploadPayload NewPayload() =>
        new(Guid.NewGuid(), "{\"SessionId\":\"abc\",\"Result\":\"Completed\"}");

    [Fact]
    public async Task Posts_session_json_verbatim_as_application_json()
    {
        var (gateway, handler) = CreateGateway();
        var payload = NewPayload();

        var result = await gateway.UploadAsync(payload);

        Assert.True(result.Success);
        Assert.Equal("POST", handler.LastMethod);
        Assert.Equal(new Uri("http://mes.local/api/sessions"), handler.LastUri);
        Assert.Equal(payload.Json, handler.LastBody);
        Assert.StartsWith("application/json", handler.LastContentType, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Unexpected_status_code_fails_with_code_in_message()
    {
        var (gateway, handler) = CreateGateway(options => options.SuccessStatusCodes = [200]);
        handler.Respond = () => new HttpResponseMessage(HttpStatusCode.InternalServerError);

        var result = await gateway.UploadAsync(NewPayload());

        Assert.False(result.Success);
        Assert.Contains("500", result.Message);
    }

    [Fact]
    public async Task Custom_success_status_codes_are_honored()
    {
        var (gateway, handler) = CreateGateway(options => options.SuccessStatusCodes = [409]);
        handler.Respond = () => new HttpResponseMessage(HttpStatusCode.Conflict);

        var result = await gateway.UploadAsync(NewPayload());

        Assert.True(result.Success);
    }

    [Fact]
    public async Task Configured_headers_and_idempotency_header_are_forwarded()
    {
        var payload = NewPayload();
        var (gateway, handler) = CreateGateway(options =>
        {
            options.Headers["Authorization"] = "Bearer secret-token";
            options.IdempotencyHeaderName = "X-Session-Id";
        });

        await gateway.UploadAsync(payload);

        Assert.Equal("Bearer secret-token", handler.LastHeaders["Authorization"]);
        Assert.Equal(payload.SessionId.ToString(), handler.LastHeaders["X-Session-Id"]);
    }

    [Fact]
    public async Task Missing_url_fails_without_sending()
    {
        var (gateway, handler) = CreateGateway(options => options.Url = null);

        var result = await gateway.UploadAsync(NewPayload());

        Assert.False(result.Success);
        Assert.Contains("Url", result.Message);
        Assert.Null(handler.LastBody);
    }

    [Fact]
    public async Task Client_timeout_returns_fail_not_throw()
    {
        var (gateway, handler) = CreateGateway();
        handler.Respond = () => throw new TaskCanceledException();

        var result = await gateway.UploadAsync(NewPayload());

        Assert.False(result.Success);
        Assert.Contains("timeout", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Caller_cancellation_propagates()
    {
        var (gateway, _) = CreateGateway();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => gateway.UploadAsync(NewPayload(), cts.Token));
    }
}
