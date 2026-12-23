using System.ClientModel;
using System.ClientModel.Primitives;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;
using AI.Ollama.Transport;

using ChatMessage = Microsoft.Extensions.AI.ChatMessage;

namespace AI.Ollama;

public sealed class OllamaChatClient : IChatClient
{
    private readonly HttpClient _httpClient;

    private readonly IChatClient _inner;

    public OllamaChatClient(
        Func<Guid> authorize,
        OllamaExecutionQuota quota)
        : this(
            authorize,
            quota,
            OllamaTerminalFactory.Create())
    {
    }

    internal OllamaChatClient(
        Func<Guid> authorize,
        OllamaExecutionQuota quota,
        HttpMessageHandler terminal)
    {
        ArgumentNullException.ThrowIfNull(authorize);
        ArgumentNullException.ThrowIfNull(quota);
        ArgumentNullException.ThrowIfNull(terminal);

        var gate = new OllamaRequestGateHandler(
            authorize,
            quota,
            terminal);

        _httpClient = new HttpClient(gate)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };

        var options = new OpenAIClientOptions
        {
            Endpoint = new Uri(OllamaPolicy.Endpoint),

            RetryPolicy = new ClientRetryPolicy(0),

            Transport =
                new HttpClientPipelineTransport(_httpClient)
        };

        var nativeClient = new ChatClient(
            OllamaPolicy.Model,
            new ApiKeyCredential("ollama"),
            options);

        _inner = nativeClient.AsIChatClient();
    }

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var deadline =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);

        deadline.CancelAfter(OllamaPolicy.RequestTimeout);

        return await _inner.GetResponseAsync(
            messages,
            ConfigureOptions(options),
            deadline.Token);
    }

    public async IAsyncEnumerable<ChatResponseUpdate>
        GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation]
            CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var deadline =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);

        deadline.CancelAfter(OllamaPolicy.RequestTimeout);

        await foreach (var update in
            _inner.GetStreamingResponseAsync(
                messages,
                ConfigureOptions(options),
                deadline.Token)
            .WithCancellation(deadline.Token))
        {
            deadline.Token.ThrowIfCancellationRequested();

            yield return update;
        }
    }

    private static ChatOptions ConfigureOptions(
        ChatOptions? original)
    {
        var options =
            original?.Clone() ?? new ChatOptions();

        if (options.ModelId is not null &&
            !StringComparer.Ordinal.Equals(
                options.ModelId,
                OllamaPolicy.Model))
        {
            throw new InvalidOperationException(
                "Overriding the approved model is prohibited.");
        }

        if (options.RawRepresentationFactory is not null)
        {
            throw new InvalidOperationException(
                "Caller-supplied native options are prohibited.");
        }

        var maximum =
            options.MaxOutputTokens ??
            OllamaPolicy.MaximumOutputTokens;

        if (maximum <= 0 ||
            maximum > OllamaPolicy.MaximumOutputTokens)
        {
            throw new InvalidOperationException(
                "Invalid output-token limit.");
        }

        options.ModelId = OllamaPolicy.Model;

        options.MaxOutputTokens = maximum;

        options.RawRepresentationFactory = _ =>
            new ChatCompletionOptions
            {
                MaxOutputTokenCount = maximum
            };

        return options;
    }

    public object? GetService(
        Type serviceType,
        object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);

        if (serviceKey is not null)
        {
            return null;
        }

        if (serviceType.IsInstanceOfType(this))
        {
            return this;
        }

        if (serviceType == typeof(ChatClientMetadata))
        {
            return _inner.GetService(serviceType);
        }

        return null;
    }

    public void Dispose()
    {
        try
        {
            _inner.Dispose();
        }
        finally
        {
            _httpClient.Dispose();
        }
    }
}