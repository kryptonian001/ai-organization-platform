using System.Text.Json;

namespace AgentEvaluationTests.Infrastructure;

internal static class OpenAIBillingResponseFixtures
{
    public static string UsageVariantWithCacheWriteField(
        JsonElement? cacheWriteField,
        string marker = "raw-cache-write",
        string model = "gpt-6-luna",
        string? serviceTier = "default")
    {
        var response = new Dictionary<string, object?>
        {
            ["id"] = $"chatcmpl-{marker}",
            ["object"] = "chat.completion",
            ["created"] = 1767225600,
            ["model"] = model,
            ["choices"] = new[]
            {
                new
                {
                    index = 0,
                    message = new { role = "assistant", content = marker },
                    finish_reason = "stop"
                }
            },
            ["usage"] = new Dictionary<string, object?>
            {
                ["prompt_tokens"] = 10_000,
                ["completion_tokens"] = 1_000,
                ["total_tokens"] = 11_000,
                ["prompt_tokens_details"] = new Dictionary<string, object?>
                {
                    ["cached_tokens"] = 4_000
                }
            }
        };

        if (cacheWriteField.HasValue)
        {
            var usage = (Dictionary<string, object?>)response["usage"]!;
            var inputDetails = (Dictionary<string, object?>)usage["prompt_tokens_details"]!;
            inputDetails["cache_write_tokens"] = cacheWriteField.Value.Clone();
        }

        if (serviceTier is not null)
        {
            response["service_tier"] = serviceTier;
        }

        return JsonSerializer.Serialize(response);
    }

    public static string ConcurrentUsageFixture(
        string marker,
        string providerRequestId,
        int inputTokens,
        int outputTokens,
        int totalTokens,
        int cachedTokens,
        int reasoningTokens,
        bool includeUsage = true)
    {
        var response = new Dictionary<string, object?>
        {
            ["id"] = providerRequestId,
            ["object"] = "chat.completion",
            ["created"] = 1767225600,
            ["model"] = "gpt-6-luna",
            ["service_tier"] = "default",
            ["choices"] = new[]
            {
                new
                {
                    index = 0,
                    message = new { role = "assistant", content = marker },
                    finish_reason = "stop"
                }
            }
        };

        if (includeUsage)
        {
            response["usage"] = new
            {
                prompt_tokens = inputTokens,
                completion_tokens = outputTokens,
                total_tokens = totalTokens,
                prompt_tokens_details = new { cached_tokens = cachedTokens },
                completion_tokens_details = new { reasoning_tokens = reasoningTokens }
            };
        }

        return JsonSerializer.Serialize(response);
    }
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

    public static string IdentityVariant(
        bool includeModel,
        bool includeTier,
        string? model,
        string? serviceTier)
    {
        var response = new Dictionary<string, object?>
        {
            ["id"] = "chatcmpl-billing-meta-identity",
            ["object"] = "chat.completion",
            ["created"] = 1767225600,
            ["choices"] = new[]
            {
                new
                {
                    index = 0,
                    message = new { role = "assistant", content = "Synthetic identity" },
                    finish_reason = "stop"
                }
            },
            ["usage"] = new
            {
                prompt_tokens = 10_000,
                completion_tokens = 1_000,
                total_tokens = 11_000
            }
        };

        if (includeModel)
        {
            response["model"] = model;
        }

        if (includeTier)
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
        return BuildStreamingFixture(
            includeUsage,
            includeCompletionMarker,
            includeDoneMarker: true);
    }

    public static string BuildStreamingFixture(
        bool includeUsage,
        bool includeFinishReason,
        bool includeDoneMarker)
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
            choices = includeFinishReason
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

        var result = $"data: {first}\n\ndata: {middle}\n\ndata: {final}\n\n";
        if (includeDoneMarker)
        {
            result += "data: [DONE]\n\n";
        }

        return result;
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
