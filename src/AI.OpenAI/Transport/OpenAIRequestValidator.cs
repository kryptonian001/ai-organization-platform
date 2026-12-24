using System.Net.Http.Headers;
using System.Text.Json;
using Organization.Application.Exceptions;
using Organization.Contracts.Security;

namespace AI.OpenAI.Transport;

public sealed class OpenAIRequestValidator
{
    private const int MaximumFunctionArgumentDepth = 32;

    private static readonly HashSet<string> AllowedProperties =
        new(StringComparer.Ordinal)
        {
            "model",
            "messages",
            "service_tier",
            "reasoning_effort",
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

    public void ValidateEnvelope(HttpRequestMessage request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var uri = request.RequestUri;

        Require(
            uri is not null &&
            uri.IsAbsoluteUri &&
            uri.Scheme == Uri.UriSchemeHttps &&
            string.Equals(
                uri.Host,
                "api.openai.com",
                StringComparison.OrdinalIgnoreCase) &&
            uri.Port == 443 &&
            uri.AbsolutePath == "/v1/chat/completions" &&
            string.IsNullOrEmpty(uri.Query) &&
            string.IsNullOrEmpty(uri.Fragment) &&
            string.IsNullOrEmpty(uri.UserInfo),
            "Unauthorized provider destination.");

        Require(
            request.Method == HttpMethod.Post,
            "Unauthorized HTTP method.");

        Require(
            request.Headers.Host is null ||
            string.Equals(
                request.Headers.Host,
                "api.openai.com",
                StringComparison.OrdinalIgnoreCase),
            "Unauthorized Host header.");

        Require(
            request.Headers.TransferEncoding.Count == 0 &&
            !request.Headers.Contains("Trailer"),
            "Unsupported HTTP framing headers.");

        Require(
            request.Content is not null,
            "Missing request content.");

        MediaTypeHeaderValue? contentType =
            request.Content!.Headers.ContentType;

        Require(
            string.Equals(
                contentType?.MediaType,
                "application/json",
                StringComparison.OrdinalIgnoreCase),
            "Unsupported request content type.");

        Require(
            request.Content.Headers.ContentEncoding.Count == 0,
            "Encoded request content is unsupported.");
    }

    public void ValidatePayload(
        ReadOnlyMemory<byte> payload,
        ProviderRequestAuthorization authorization)
    {
        Require(
            authorization.Provider == "OpenAI",
            "Unauthorized provider.");

        Require(
            authorization.ProcessingTier == "Standard",
            "Unauthorized processing tier.");

        try
        {
            using var document = JsonDocument.Parse(
                payload,
                new JsonDocumentOptions
                {
                    AllowTrailingCommas = false,
                    CommentHandling =
                        JsonCommentHandling.Disallow,
                    MaxDepth = 64
                });

            var root = document.RootElement;

            Require(
                root.ValueKind == JsonValueKind.Object,
                "Invalid request object.");

            RejectDuplicateProperties(root);

            foreach (var property in root.EnumerateObject())
            {
                Require(
                    AllowedProperties.Contains(property.Name),
                    "Unsupported request property.");
            }

            Require(
                ReadString(root, "model") ==
                    authorization.Model,
                "Unauthorized model.");

            Require(
                ReadString(root, "service_tier") == "default",
                "Unauthorized service tier.");

            Require(
                ReadString(root, "reasoning_effort") == "none",
                "Unauthorized reasoning effort.");

            Require(
                root.TryGetProperty(
                    "max_completion_tokens",
                    out var maximum) &&
                maximum.ValueKind == JsonValueKind.Number &&
                maximum.TryGetInt32(out var tokenLimit) &&
                tokenLimit > 0 &&
                tokenLimit ==
                    authorization.MaximumOutputTokens,
                "Unauthorized output-token limit.");

            var streaming = false;

            if (root.TryGetProperty("stream", out var stream))
            {
                Require(
                    stream.ValueKind is
                        JsonValueKind.True or
                        JsonValueKind.False,
                    "Invalid streaming option.");

                streaming = stream.GetBoolean();
            }

            Require(
                streaming == authorization.IsStreaming,
                "Unauthorized streaming mode.");

            ValidateMessages(root);

            var functionNames = ValidateTools(root);

            ValidateToolChoice(root, functionNames);
            ValidateResponseFormat(root);
            ValidateStreamOptions(root, streaming);
        }
        catch (JsonException)
        {
            throw new ProviderRequestRejectedException(
                "Malformed request JSON.");
        }
    }

    private static void ValidateMessages(JsonElement root)
    {
        Require(
            root.TryGetProperty("messages", out var messages) &&
            messages.ValueKind == JsonValueKind.Array &&
            messages.GetArrayLength() > 0,
            "Invalid request messages.");

        foreach (var message in messages.EnumerateArray())
        {
            Require(
                message.ValueKind == JsonValueKind.Object,
                "Invalid message.");

            var role = ReadString(message, "role");

            Require(
                role is "system" or "developer" or
                    "user" or "assistant" or "tool",
                "Unsupported message role.");

            foreach (var property in message.EnumerateObject())
            {
                Require(
                    property.Name is "role" or "content" or
                        "name" or "tool_calls" or "tool_call_id" or
                        "refusal",
                    "Unsupported message property.");
            }

            if (message.TryGetProperty(
                "content", out var content))
            {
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
                            part.ValueKind == JsonValueKind.Object &&
                            ReadString(part, "type") == "text" &&
                            ReadString(part, "text") is not null,
                            "Only text content is supported.");

                        foreach (var property in
                            part.EnumerateObject())
                        {
                            Require(
                                property.Name is "type" or "text",
                                "Unsupported text content property.");
                        }
                    }
                }
            }

            if (message.TryGetProperty(
                "tool_calls", out var calls))
            {
                Require(
                    role == "assistant" &&
                    calls.ValueKind == JsonValueKind.Array,
                    "Invalid tool-call message.");

                foreach (var call in calls.EnumerateArray())
                {
                    Require(
                        call.ValueKind == JsonValueKind.Object &&
                        ReadString(call, "type") == "function",
                        "Unsupported tool call.");

                    Require(
                        call.TryGetProperty(
                            "function", out var function) &&
                        function.ValueKind == JsonValueKind.Object &&
                        ReadString(function, "name") is not null &&
                        ReadString(function, "arguments") is not null,
                        "Invalid function call.");

                    foreach (var property in call.EnumerateObject())
                    {
                        Require(
                            property.Name is "id" or "type" or "function",
                            "Unsupported tool call property.");
                    }

                    Require(
                        !string.IsNullOrWhiteSpace(
                            ReadString(call, "id")),
                        "Tool call identity is required.");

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
                    MaxDepth = MaximumFunctionArgumentDepth + 1,
                    AllowTrailingCommas = false,
                    CommentHandling =
                        JsonCommentHandling.Disallow
                });

            Require(
                document.RootElement.ValueKind ==
                    JsonValueKind.Object,
                "Function arguments must be a JSON object.");

            RejectDuplicateProperties(document.RootElement);
        }
        catch (JsonException)
        {
            throw new ProviderRequestRejectedException(
                "Invalid function argument JSON.");
        }
    }


    private static HashSet<string> ValidateTools(JsonElement root)
    {
        var functionNames = new HashSet<string>(
            StringComparer.Ordinal);

        if (!root.TryGetProperty("tools", out var tools))
        {
            return functionNames;
        }

        Require(
            tools.ValueKind == JsonValueKind.Array,
            "Invalid tool definitions.");

        foreach (var tool in tools.EnumerateArray())
        {
            Require(
                tool.ValueKind == JsonValueKind.Object &&
                ReadString(tool, "type") == "function" &&
                tool.TryGetProperty("function", out _) &&
                tool.GetProperty("function").ValueKind ==
                    JsonValueKind.Object,
                "Only function tools are supported.");

            foreach (var property in tool.EnumerateObject())
            {
                Require(
                    property.Name is "type" or "function",
                    "Unsupported tool property.");
            }

            var function = tool.GetProperty("function");

            var functionName = ReadString(function, "name");

            Require(
                !string.IsNullOrWhiteSpace(functionName),
                "Invalid function tool name.");

            Require(
                functionNames.Add(functionName!),
                "Duplicate function tool name.");
        }

        return functionNames;
    }

    private static void ValidateToolChoice(
    JsonElement root,
    HashSet<string> functionNames)
    {
        if (!root.TryGetProperty(
            "tool_choice", out var choice))
        {
            return;
        }

        if (choice.ValueKind == JsonValueKind.String)
        {
            var mode = choice.GetString();

            switch (mode)
            {
                case "none":
                case "auto":
                    return;

                case "required":
                    Require(
                        functionNames.Count > 0,
                        "Required tool choice requires function tools.");

                    return;

                default:
                    throw new ProviderRequestRejectedException(
                        "Unsupported tool choice.");
            }
        }

        Require(
            choice.ValueKind == JsonValueKind.Object,
            "Invalid tool choice.");

        foreach (var property in choice.EnumerateObject())
        {
            Require(
                property.Name is "type" or "function",
                "Unsupported tool choice property.");
        }

        Require(
            ReadString(choice, "type") == "function",
            "Only function tool choices are supported.");

        Require(
            choice.TryGetProperty("function", out _) &&
            choice.GetProperty("function").ValueKind ==
                JsonValueKind.Object,
            "Invalid function tool choice.");

        var function = choice.GetProperty("function");

        foreach (var property in function.EnumerateObject())
        {
            Require(
                property.Name == "name",
                "Unsupported function tool choice property.");
        }

        var functionName = ReadString(function, "name");

        Require(
            !string.IsNullOrWhiteSpace(functionName),
            "Invalid function tool choice name.");

        Require(
            functionNames.Contains(functionName!),
            "Selected function tool is not declared.");
    }

    private static void ValidateResponseFormat(JsonElement root)
    {
        if (!root.TryGetProperty(
            "response_format", out var format))
        {
            return;
        }

        Require(
            format.ValueKind == JsonValueKind.Object &&
            ReadString(format, "type") is
                "text" or "json_object" or "json_schema",
            "Unsupported response format.");
    }

    private static void ValidateStreamOptions(
        JsonElement root,
        bool streaming)
    {
        if (!root.TryGetProperty(
            "stream_options", out var options))
        {
            return;
        }

        Require(
            streaming &&
            options.ValueKind == JsonValueKind.Object,
            "Invalid stream options.");

        foreach (var property in options.EnumerateObject())
        {
            Require(
                property.Name == "include_usage" &&
                property.Value.ValueKind is
                    JsonValueKind.True or JsonValueKind.False,
                "Unsupported stream option.");
        }
    }

    private static void RejectDuplicateProperties(
        JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(
                StringComparer.Ordinal);

            foreach (var property in element.EnumerateObject())
            {
                Require(
                    names.Add(property.Name),
                    "Duplicate JSON property.");

                RejectDuplicateProperties(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                RejectDuplicateProperties(item);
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
        string reason)
    {
        if (!condition)
        {
            throw new ProviderRequestRejectedException(reason);
        }
    }
}