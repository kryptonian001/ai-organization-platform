using System.Collections.Concurrent;
using System.Net;
using System.Text;

namespace AgentEvaluationTests.Infrastructure;

internal sealed record SyntheticBillingResponse(
    string Body,
    string ContentType,
    HttpStatusCode StatusCode,
    string ProviderRequestId);

internal sealed class SyntheticRequestCheckpoint : IDisposable
{
    private readonly TaskCompletionSource<bool> _entered =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<bool> _released =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task EnterAndWaitAsync(CancellationToken cancellationToken)
    {
        _entered.TrySetResult(true);
        await _released.Task.WaitAsync(cancellationToken);
    }

    public Task WaitUntilEnteredAsync(CancellationToken cancellationToken)
    {
        return _entered.Task.WaitAsync(cancellationToken);
    }

    public Task WaitUntilReleasedAsync(CancellationToken cancellationToken)
    {
        return _released.Task.WaitAsync(cancellationToken);
    }

    public void Release()
    {
        _released.TrySetResult(true);
    }

    public void Dispose() => Release();
}

internal sealed class SyntheticOpenAIBillingTransport : HttpMessageHandler
{
    private readonly ConcurrentQueue<(string Body, string ContentType, HttpStatusCode StatusCode, Dictionary<string, string>? Headers)> _responses = new();
    private readonly ConcurrentQueue<string> _requests = new();
    private Func<HttpRequestMessage, string, CancellationToken, Task<SyntheticBillingResponse>>? _requestSpecificResponseFactory;
    private Func<HttpRequestMessage, string, CancellationToken, Task<HttpResponseMessage>>? _rawResponseFactory;
    private Action<HttpRequestMessage, string>? _beforeSend;
    private SyntheticRequestCheckpoint? _terminalCheckpoint;
    private string? _terminalCheckpointMarker;

    public int SendCount => _requests.Count;
    public string[] Requests => _requests.ToArray();

    public static string MatchUserMarker(string body, params string[] markers) =>
        FindUserMarker(body, markers, required: true)!;

    private static string? FindUserMarker(string body, string[] markers, bool required)
    {
        using var document = System.Text.Json.JsonDocument.Parse(body);
        var matches = document.RootElement.GetProperty("messages").EnumerateArray()
            .Where(message => message.GetProperty("role").GetString() == "user")
            .Select(message => message.GetProperty("content"))
            .Where(content => content.ValueKind == System.Text.Json.JsonValueKind.String)
            .Select(content => content.GetString())
            .Where(content => content is not null && markers.Contains(content, StringComparer.Ordinal))
            .ToArray();
        if (matches.Length > 1 || (required && matches.Length != 1))
            throw new InvalidOperationException("Synthetic request has unmatched or ambiguous fixture markers.");
        return matches.SingleOrDefault();
    }

    public void SetRequestSpecificResponseFactory(
        Func<HttpRequestMessage, string, CancellationToken, Task<SyntheticBillingResponse>> factory)
    {
        _requestSpecificResponseFactory = factory;
    }

    public void SetRawResponseFactory(
        Func<HttpRequestMessage, string, CancellationToken, Task<HttpResponseMessage>> factory)
    {
        _rawResponseFactory = factory;
    }

    public void SetBeforeSend(Action<HttpRequestMessage, string> callback)
    {
        _beforeSend = callback;
    }

    public void SetTerminalCheckpoint(SyntheticRequestCheckpoint checkpoint)
    {
        _terminalCheckpoint = checkpoint;
    }

    public void SetTerminalCheckpoint(SyntheticRequestCheckpoint checkpoint, string marker)
    {
        _terminalCheckpoint = checkpoint;
        _terminalCheckpointMarker = marker;
    }

    public void ClearTerminalCheckpoint()
    {
        _terminalCheckpoint = null;
        _terminalCheckpointMarker = null;
    }

    public void EnqueueJson(string body, HttpStatusCode statusCode = HttpStatusCode.OK, string requestId = "req_synthetic_billing")
    {
        _responses.Enqueue((body, "application/json", statusCode,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["x-request-id"] = requestId
            }));
    }

    public void EnqueueSse(string body, string requestId = "req_synthetic_billing_stream")
    {
        _responses.Enqueue((body, "text/event-stream", HttpStatusCode.OK,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["x-request-id"] = requestId
            }));
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (request.Method != HttpMethod.Post)
        {
            throw new InvalidOperationException("Unexpected synthetic provider method.");
        }

        if (request.RequestUri?.AbsolutePath != "/v1/chat/completions")
        {
            throw new InvalidOperationException("Unexpected synthetic provider endpoint.");
        }

        var body = request.Content is null
            ? string.Empty
            : await request.Content.ReadAsStringAsync(cancellationToken);

        _requests.Enqueue(body);
        _beforeSend?.Invoke(request, body);

        if (_terminalCheckpoint is not null &&
            (_terminalCheckpointMarker is null ||
             FindUserMarker(body, [_terminalCheckpointMarker], required: false) is not null))
        {
            await _terminalCheckpoint.EnterAndWaitAsync(cancellationToken);
        }

        if (_rawResponseFactory is not null)
        {
            return await _rawResponseFactory(request, body, cancellationToken);
        }

        if (_requestSpecificResponseFactory is not null)
        {
            var specific = await _requestSpecificResponseFactory(
                request,
                body,
                cancellationToken);

            return CreateResponse(
                specific.Body,
                specific.ContentType,
                specific.StatusCode,
                specific.ProviderRequestId);
        }

        if (!_responses.TryDequeue(out var response))
        {
            throw new InvalidOperationException("No synthetic provider billing response remains.");
        }

        return CreateResponse(
            response.Body,
            response.ContentType,
            response.StatusCode,
            response.Headers is not null &&
            response.Headers.TryGetValue("x-request-id", out var requestId)
                ? requestId
                : "req_synthetic_billing");
    }

    private static HttpResponseMessage CreateResponse(
        string body,
        string contentType,
        HttpStatusCode statusCode,
        string providerRequestId)
    {
        var result = new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(body, Encoding.UTF8, contentType)
        };

        result.Headers.TryAddWithoutValidation("x-request-id", providerRequestId);

        return result;
    }

    protected override HttpResponseMessage Send(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("Synchronous synthetic billing transport is not supported.");
    }
}
