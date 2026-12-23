using System.Text.Json;

namespace AI.Ollama.Transport;

public sealed class OllamaRequestGateHandler
    : DelegatingHandler
{
    private readonly Func<Guid> _authorize;

    private readonly OllamaExecutionQuota _quota;

    private const int MaximumFunctionArgumentDepth = 32;

    private static readonly HashSet<string> AllowedProperties =
        new(StringComparer.Ordinal)
        {
            "model",
            "messages",
            "max_tokens",
            "max_completion_tokens",
            "stream",
            "stream_options",
            "tools",
            "tool_choice",
            "parallel_tool_calls",
            "response_format",
            "temperature",
            "top_p",
            "frequency_penalty",
            "presence_penalty",
            "stop",
            "seed"
        };

    public OllamaRequestGateHandler(
        Func<Guid> authorize,
        OllamaExecutionQuota quota,
        HttpMessageHandler terminal)
        : base(terminal)
    {
        _authorize = authorize;
        _quota = quota;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ValidateEnvelope(request);

        _authorize();

        await request.Content!.LoadIntoBufferAsync(
            OllamaPolicy.MaximumRequestBytes,
            cancellationToken);

        var payload =
            await request.Content.ReadAsByteArrayAsync(
                cancellationToken);

        Require(
            payload.Length <= OllamaPolicy.MaximumRequestBytes,
            "Local inference payload limit exceeded.");

        ValidatePayload(payload);

        cancellationToken.ThrowIfCancellationRequested();

        var executionId = _authorize();

        _quota.ReserveRequest(executionId);

        cancellationToken.ThrowIfCancellationRequested();

        return await base.SendAsync(
            request,
            cancellationToken);
    }

    private static void ValidateEnvelope(
        HttpRequestMessage request)
    {
        var uri = request.RequestUri;

        Require(
            uri is not null &&
            uri.IsAbsoluteUri &&
            uri.Scheme == Uri.UriSchemeHttp &&
            uri.Host == "127.0.0.1" &&
            uri.Port == 11434 &&
            uri.AbsolutePath == "/v1/chat/completions" &&
            string.IsNullOrEmpty(uri.Query) &&
            string.IsNullOrEmpty(uri.Fragment) &&
            string.IsNullOrEmpty(uri.UserInfo),
            "Unauthorized Ollama destination.");

        Require(
            request.Method == HttpMethod.Post,
            "Unauthorized HTTP method.");

        Require(
            request.Headers.Host is null ||
            request.Headers.Host == "127.0.0.1:11434",
            "Unauthorized Host header.");

        Require(
            request.Headers.TransferEncoding.Count == 0 &&
            !request.Headers.Contains("Trailer"),
            "Unsupported HTTP framing.");

        Require(
            request.Content is not null &&
            request.Content.Headers.ContentType?.MediaType ==
                "application/json" &&
            request.Content.Headers.ContentEncoding.Count == 0,
            "Unsupported request content.");

        Require(
            request.Content!.Headers.ContentLength is null ||
            request.Content.Headers.ContentLength <=
                OllamaPolicy.MaximumRequestBytes,
            "Local inference payload limit exceeded.");
    }

    private static void ValidatePayload(byte[] payload)
    {
        using var document = JsonDocument.Parse(payload);

        var root = document.RootElement;

        Require(
            root.ValueKind == JsonValueKind.Object,
            "Invalid request object.");

        RejectDuplicates(root);

        foreach (var property in root.EnumerateObject())
        {
            Require(
                AllowedProperties.Contains(property.Name),
                "Unsupported local inference property.");
        }

        Require(
            ReadString(root, "model") == OllamaPolicy.Model,
            "Unauthorized Ollama model.");

        var hasMaxTokens =
            root.TryGetProperty("max_tokens", out var max);

        var hasMaxCompletionTokens =
            root.TryGetProperty(
                "max_completion_tokens",
                out var completionMax);

        Require(
            hasMaxTokens != hasMaxCompletionTokens,
            "Exactly one output-token limit is required.");

        var limit = hasMaxTokens ? max : completionMax;

        Require(
            limit.ValueKind == JsonValueKind.Number &&
            limit.TryGetInt32(out var tokenCount) &&
            tokenCount > 0 &&
            tokenCount <= OllamaPolicy.MaximumOutputTokens,
            "Unauthorized output-token limit.");

        if (root.TryGetProperty("stream", out var stream))
        {
            Require(
                stream.ValueKind is
                    JsonValueKind.True or JsonValueKind.False,
                "Invalid streaming option.");
        }

        ValidateMessages(root);

        if (root.TryGetProperty("tools", out var tools))
        {
            Require(
                tools.ValueKind == JsonValueKind.Array,
                "Invalid tool definitions.");

            foreach (var tool in tools.EnumerateArray())
            {
                Require(
                    ReadString(tool, "type") == "function",
                    "Only function tools are supported.");
            }
        }
    }

    private static void ValidateMessages(JsonElement root)
    {
        Require(
            root.TryGetProperty("messages", out var messages) &&
            messages.ValueKind == JsonValueKind.Array &&
            messages.GetArrayLength() > 0,
            "Invalid messages.");

        foreach (var message in messages.EnumerateArray())
        {
            Require(
                message.ValueKind == JsonValueKind.Object,
                "Invalid message.");

            Require(
                ReadString(message, "role") is
                    "system" or "developer" or "user"
                    or "assistant" or "tool",
                "Unsupported message role.");

            foreach (var property in message.EnumerateObject())
            {
                Require(
                    property.Name is
                        "role" or "content" or "name"
                        or "tool_calls" or "tool_call_id"
                        or "refusal",
                    "Unsupported message property.");
            }

            if (message.TryGetProperty(
                "tool_calls",
                out var toolCalls))
            {
                Require(
                    ReadString(message, "role") == "assistant",
                    "Tool calls require an assistant message.");

                ValidateToolCalls(toolCalls);
            }

            if (!message.TryGetProperty(
                    "content", out var content))
            {
                continue;
            }

            Require(
                content.ValueKind is
                    JsonValueKind.String or
                    JsonValueKind.Null or
                    JsonValueKind.Array,
                "Unsupported message content.");

            if (content.ValueKind == JsonValueKind.Array)
            {
                foreach (var part in content.EnumerateArray())
                {
                    Require(
                        ReadString(part, "type") == "text" &&
                        ReadString(part, "text") is not null,
                        "Only text content is supported.");
                }
            }
        }
    }

    private static void ValidateToolCalls(
    JsonElement toolCalls)
    {
        Require(
            toolCalls.ValueKind == JsonValueKind.Array,
            "Invalid assistant tool calls.");

        foreach (var toolCall in toolCalls.EnumerateArray())
        {
            Require(
                toolCall.ValueKind == JsonValueKind.Object,
                "Invalid tool call.");

            foreach (var property in toolCall.EnumerateObject())
            {
                Require(
                    property.Name is "id" or "type" or "function",
                    "Unsupported tool call property.");
            }

            Require(
                ReadString(toolCall, "type") == "function",
                "Only function tool calls are supported.");

            Require(
                !string.IsNullOrWhiteSpace(
                    ReadString(toolCall, "id")),
                "Tool call identity is required.");

            Require(
                toolCall.TryGetProperty(
                    "function",
                    out var function) &&
                function.ValueKind == JsonValueKind.Object,
                "Invalid function tool call.");

            foreach (var property in function.EnumerateObject())
            {
                Require(
                    property.Name is "name" or "arguments",
                    "Unsupported function property.");
            }

            Require(
                !string.IsNullOrWhiteSpace(
                    ReadString(function, "name")),
                "Function name is required.");

            ValidateFunctionArguments(
                ReadString(function, "arguments"));
        }
    }

    private static void ValidateFunctionArguments(
    string? arguments)
    {
        Require(
            !string.IsNullOrWhiteSpace(arguments),
            "Function arguments must be serialized JSON.");

        try
        {
            using var document = JsonDocument.Parse(
                arguments!,
                new JsonDocumentOptions
                {
                    MaxDepth = MaximumFunctionArgumentDepth,
                    AllowTrailingCommas = false,
                    CommentHandling = JsonCommentHandling.Disallow
                });

            Require(
                document.RootElement.ValueKind ==
                    JsonValueKind.Object,
                "Function arguments must be a JSON object.");

            RejectDuplicates(document.RootElement);
        }
        catch (JsonException)
        {
            throw new InvalidOperationException(
                "Invalid function argument JSON.");
        }
    }

    private static void RejectDuplicates(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(
                StringComparer.Ordinal);

            foreach (var property in value.EnumerateObject())
            {
                Require(
                    names.Add(property.Name),
                    "Duplicate request property.");

                RejectDuplicates(property.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                RejectDuplicates(item);
            }
        }
    }

    private static string? ReadString(
        JsonElement element,
        string name)
    {
        return element.ValueKind == JsonValueKind.Object &&
               element.TryGetProperty(name, out var value) &&
               value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static void Require(
        bool condition,
        string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}