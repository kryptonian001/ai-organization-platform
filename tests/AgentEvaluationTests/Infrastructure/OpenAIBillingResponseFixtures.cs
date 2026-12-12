using System.Text.Json;

namespace AgentEvaluationTests.Infrastructure;

internal static class OpenAIBillingResponseFixtures
{
    public static string CompleteUsageFixture()
    {
        return JsonSerializer.Serialize(new
        {
            id = "chatcmpl-billing-meta-001",
            @object = "chat.completion",
            created = 1767225600,
            model = "gpt-6-luna",
            service_tier = "default",
            choices = new[]
            {
                new
                {
                    index = 0,
                    message = new { role = "assistant", content = "Synthetic billing response" },
                    finish_reason = "stop"
                }
            },
            usage = new
            {
                prompt_tokens = 10_000,
                completion_tokens = 1_000,
                total_tokens = 11_000,
                prompt_tokens_details = new
                {
                    cached_tokens = 4_000,
                    // Intentionally supplied as an extension-only Chat synthetic field.
                    // This file is not evidence that Chat Completions officially returns it.
                    cache_write_tokens = 2_000
                },
                completion_tokens_details = new
                {
                    reasoning_tokens = 300
                }
            }
        });
    }

    public static string UsageVariant(
        object? usage,
        string model = "gpt-6-luna",
        string? serviceTier = "default")
    {
        var response = new Dictionary<string, object?>
        {
            ["id"] = "chatcmpl-billing-meta-variant",
            ["object"] = "chat.completion",
            ["created"] = 1767225600,
            ["model"] = model,
            ["choices"] = new[]
            {
                new
                {
                    index = 0,
                    message = new { role = "assistant", content = "Synthetic variant" },
                    finish_reason = "stop"
                }
            }
        };

        if (usage is not null)
        {
            response["usage"] = usage;
        }

        if (serviceTier is not null)
        {
            response["service_tier"] = serviceTier;
        }

        return JsonSerializer.Serialize(response);
    }

    public static string UsageVariantExplicitNull(
        string model = "gpt-6-luna",
        string? serviceTier = "default")
    {
        var response = new Dictionary<string, object?>
        {
            ["id"] = "chatcmpl-billing-meta-explicit-null",
            ["object"] = "chat.completion",
            ["created"] = 1767225600,
            ["model"] = model,
            ["usage"] = null,
            ["choices"] = new[]
            {
                new
                {
                    index = 0,
                    message = new { role = "assistant", content = "Synthetic explicit null usage" },
                    finish_reason = "stop"
                }
            }
        };

        if (serviceTier is not null)
        {
            response["service_tier"] = serviceTier;
        }

        return JsonSerializer.Serialize(response);
    }

    public static string CompleteUsageWithMalformedProperty(string propertyValue)
    {
        return JsonSerializer.Serialize(new
        {
            id = "chatcmpl-billing-meta-malformed",
            @object = "chat.completion",
            created = 1767225600,
            model = "gpt-6-luna",
            service_tier = "default",
            choices = new[]
            {
                new
                {
                    index = 0,
                    message = new { role = "assistant", content = "Malformed usage" },
                    finish_reason = "stop"
                }
            },
            usage = new
            {
                prompt_tokens = propertyValue,
                completion_tokens = 1_000,
                total_tokens = 11_000
            }
        });
    }

    public static string StreamingFixture(bool includeUsage = true, bool includeCompletionMarker = true)
    {
        var first = JsonSerializer.Serialize(new
        {
            id = "chatcmpl-billing-stream",
            @object = "chat.completion.chunk",
            created = 1767225600,
            model = "gpt-6-luna",
            service_tier = "default",
            choices = new[]
            {
                new
                {
                    index = 0,
                    delta = new { role = "assistant", content = "Synthetic " },
                    finish_reason = (string?)null
                }
            }
        });

        var middle = JsonSerializer.Serialize(new
        {
            id = "chatcmpl-billing-stream",
            @object = "chat.completion.chunk",
            created = 1767225600,
            model = "gpt-6-luna",
            service_tier = "default",
            choices = new[]
            {
                new
                {
                    index = 0,
                    delta = new { content = "streaming" },
                    finish_reason = (string?)null
                }
            }
        });

        var final = JsonSerializer.Serialize(new
        {
            id = "chatcmpl-billing-stream",
            @object = "chat.completion.chunk",
            created = 1767225600,
            model = "gpt-6-luna",
            service_tier = "default",
            choices = includeCompletionMarker
                ? new[]
                {
                    new
                    {
                        index = 0,
                        delta = new { },
                        finish_reason = "stop"
                    }
                }
                : Array.Empty<object>(),
            usage = includeUsage
                ? new
                {
                    prompt_tokens = 10_000,
                    completion_tokens = 1_000,
                    total_tokens = 11_000,
                    prompt_tokens_details = new
                    {
                        cached_tokens = 4_000,
                        cache_write_tokens = 2_000
                    },
                    completion_tokens_details = new
                    {
                        reasoning_tokens = 300
                    }
                }
                : null
        });

        return $"data: {first}\n\ndata: {middle}\n\ndata: {final}\n\ndata: [DONE]\n\n";
    }

    public static string MultipleUsageStreamingFixture()
    {
        var firstUsage = JsonSerializer.Serialize(new
        {
            id = "chatcmpl-billing-stream-multiple",
            @object = "chat.completion.chunk",
            created = 1767225600,
            model = "gpt-6-luna",
            choices = Array.Empty<object>(),
            usage = new
            {
                prompt_tokens = 10_000,
                completion_tokens = 500,
                total_tokens = 10_500
            }
        });

        var secondUsage = JsonSerializer.Serialize(new
        {
            id = "chatcmpl-billing-stream-multiple",
            @object = "chat.completion.chunk",
            created = 1767225600,
            model = "gpt-6-luna",
            choices = Array.Empty<object>(),
            usage = new
            {
                prompt_tokens = 10_000,
                completion_tokens = 1_000,
                total_tokens = 11_000,
                prompt_tokens_details = new { cached_tokens = 4_000 }
            }
        });

        return $"data: {firstUsage}\n\ndata: {secondUsage}\n\ndata: [DONE]\n\n";
    }
}
