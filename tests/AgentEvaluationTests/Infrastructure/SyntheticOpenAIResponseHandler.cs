using System.Collections.Concurrent;
using System.Net;
using System.Text;

namespace AgentEvaluationTests.Infrastructure;

internal sealed class SyntheticOpenAIResponseHandler(
    IEnumerable<(string Body, string ContentType)> responses,
    HttpStatusCode statusCode = HttpStatusCode.OK) : HttpMessageHandler
{
    private readonly ConcurrentQueue<(string Body, string ContentType)> _responses = new(responses);
    private readonly ConcurrentQueue<string> _requests = new();

    public string[] Requests => _requests.ToArray();

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request.Method != HttpMethod.Post || request.RequestUri?.AbsolutePath != "/v1/chat/completions")
        {
            throw new InvalidOperationException("Unexpected synthetic provider request.");
        }

        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        _requests.Enqueue(body);
        if (!_responses.TryDequeue(out var response))
        {
            throw new InvalidOperationException("No synthetic provider response remains.");
        }

        return new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(response.Body, Encoding.UTF8, response.ContentType)
        };
    }

    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Synchronous provider calls are not supported by this synthetic transport.");
}
