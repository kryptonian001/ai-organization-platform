using System.Text.Json;

namespace AgentEvaluationTests.Infrastructure;

internal static class SyntheticOpenAIResponses
{
    public static string Completion(string? tier = "default", string content = "Synthetic response")
    {
        var response = new Dictionary<string, object?>
        {
            ["id"] = "chatcmpl-synthetic",
            ["object"] = "chat.completion",
            ["created"] = 1767225600,
            ["model"] = "gpt-6-luna",
            ["choices"] = new[] { new { index = 0, message = new { role = "assistant", content }, finish_reason = "stop" } },
            ["usage"] = new { prompt_tokens = 1000, completion_tokens = 500, total_tokens = 1500, prompt_tokens_details = new { cached_tokens = 200 } }
        };
        if (tier is not null)
        {
            response["service_tier"] = tier;
        }
        return JsonSerializer.Serialize(response);
    }

    public static string ToolCall() => JsonSerializer.Serialize(new
    {
        id = "chatcmpl-synthetic-tool", @object = "chat.completion", created = 1767225600,
        model = "gpt-6-luna", service_tier = "default",
        choices = new[] { new { index = 0, message = new { role = "assistant", content = (string?)null,
            tool_calls = new[] { new { id = "call-synthetic", type = "function", function = new { name = "synthetic_tool", arguments = "{}" } } } },
            finish_reason = "tool_calls" } },
        usage = new { prompt_tokens = 1000, completion_tokens = 500, total_tokens = 1500 }
    });

    public static string Stream(string firstTier = "default", string finalTier = "default")
    {
        var first = JsonSerializer.Serialize(new
        {
            id = "chatcmpl-synthetic-stream", @object = "chat.completion.chunk", created = 1767225600,
            model = "gpt-6-luna", service_tier = firstTier,
            choices = new[] { new { index = 0, delta = new { role = "assistant", content = "Synthetic response" }, finish_reason = (string?)null } }
        });
        var final = JsonSerializer.Serialize(new
        {
            id = "chatcmpl-synthetic-stream", @object = "chat.completion.chunk", created = 1767225600,
            model = "gpt-6-luna", service_tier = finalTier,
            choices = new[] { new { index = 0, delta = new { }, finish_reason = "stop" } }
        });
        var usage = JsonSerializer.Serialize(new
        {
            id = "chatcmpl-synthetic-stream", @object = "chat.completion.chunk", created = 1767225600,
            model = "gpt-6-luna", service_tier = finalTier, choices = Array.Empty<object>(),
            usage = new { prompt_tokens = 1000, completion_tokens = 500, total_tokens = 1500, prompt_tokens_details = new { cached_tokens = 200 } }
        });
        return $"data: {first}\n\ndata: {final}\n\ndata: {usage}\n\ndata: [DONE]\n\n";
    }
}
