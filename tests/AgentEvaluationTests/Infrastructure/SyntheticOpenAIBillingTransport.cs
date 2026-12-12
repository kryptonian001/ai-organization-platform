using System.Collections.Concurrent;
using System.Net;
using System.Text;

namespace AgentEvaluationTests.Infrastructure;

internal sealed class SyntheticOpenAIBillingTransport : HttpMessageHandler
{
    private readonly ConcurrentQueue<(string Body, string ContentType, HttpStatusCode StatusCode, Dictionary<string, string>? Headers)> _responses = new();
    private readonly ConcurrentQueue<string> _requests = new();

    public int SendCount => _requests.Count;
    public string[] Requests => _requests.ToArray();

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

        if (!_responses.TryDequeue(out var response))
        {
            throw new InvalidOperationException("No synthetic provider billing response remains.");
        }

        var result = new HttpResponseMessage(response.StatusCode)
        {
            Content = new StringContent(response.Body, Encoding.UTF8, response.ContentType)
        };

        if (response.Headers is not null)
        {
            foreach (var header in response.Headers)
            {
                result.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        return result;
    }

    protected override HttpResponseMessage Send(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("Synchronous synthetic billing transport is not supported.");
    }
}
