using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using AI.Ollama;
using AI.Ollama.Transport;

namespace AgentEvaluationTests.Infrastructure;

internal sealed record CapturedOllamaRequest(
    string Method,
    string Uri,
    string? Host,
    string? ContentType,
    string Body);

internal sealed class SyntheticOllamaTerminalHandler(
    Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
    : HttpMessageHandler
{
    private readonly ConcurrentQueue<CapturedOllamaRequest> _requests = new();

    internal IReadOnlyList<CapturedOllamaRequest> Requests => _requests.ToArray();

    internal int SendCount => _requests.Count;

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var body = request.Content is null
            ? string.Empty
            : await request.Content.ReadAsStringAsync(cancellationToken);

        _requests.Enqueue(new CapturedOllamaRequest(
            request.Method.Method,
            request.RequestUri?.AbsoluteUri ?? string.Empty,
            request.Headers.Host,
            request.Content?.Headers.ContentType?.MediaType,
            body));

        return await respond(request, cancellationToken);
    }

    protected override HttpResponseMessage Send(
        HttpRequestMessage request,
        CancellationToken cancellationToken) =>
        throw new InvalidOperationException(
            "Synchronous requests are not supported by the synthetic transport.");
}

internal sealed class SyntheticOllamaTerminalFactory(
    HttpMessageHandler handler) : OllamaTerminalFactory
{
    public override HttpMessageHandler Create() => handler;
}

internal static class SyntheticOllamaResponses
{
    internal static HttpResponseMessage Completion(
        string text = "Synthetic Ollama response",
        HttpStatusCode statusCode = HttpStatusCode.OK)
    {
        var payload = JsonSerializer.Serialize(new
        {
            id = "chatcmpl-ollama-synthetic",
            @object = "chat.completion",
            created = 1767225600,
            model = OllamaPolicy.Model,
            choices = new[]
            {
                new
                {
                    index = 0,
                    message = new { role = "assistant", content = text },
                    finish_reason = "stop"
                }
            },
            usage = new
            {
                prompt_tokens = 13,
                completion_tokens = 7,
                total_tokens = 20
            }
        });

        return JsonResponse(payload, statusCode);
    }

    internal static HttpResponseMessage ToolCall(
        string name = "SyntheticTool")
    {
        var payload = JsonSerializer.Serialize(new
        {
            id = "chatcmpl-ollama-tool",
            @object = "chat.completion",
            created = 1767225600,
            model = OllamaPolicy.Model,
            choices = new[]
            {
                new
                {
                    index = 0,
                    message = new
                    {
                        role = "assistant",
                        content = (string?)null,
                        tool_calls = new[]
                        {
                            new
                            {
                                id = "call-ollama-synthetic",
                                type = "function",
                                function = new { name, arguments = "{}" }
                            }
                        }
                    },
                    finish_reason = "tool_calls"
                }
            },
            usage = new
            {
                prompt_tokens = 17,
                completion_tokens = 4,
                total_tokens = 21
            }
        });

        return JsonResponse(payload, HttpStatusCode.OK);
    }

    internal static HttpResponseMessage JsonResponse(
        string payload,
        HttpStatusCode statusCode = HttpStatusCode.OK) =>
        new(statusCode)
        {
            Content = new StringContent(
                payload,
                Encoding.UTF8,
                "application/json")
        };
}
