using System.ClientModel;
using System.ClientModel.Primitives;
using System.Text.Json;
using AgentEvaluationTests.Infrastructure;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;
using Xunit;

#pragma warning disable OPENAI001
#pragma warning disable SCME0001

namespace AgentEvaluationTests.Financial.PricingMetadata;

public sealed class OpenAIRawBillingMetadataTests
{
    [Theory]
    [InlineData("absent")]
    [InlineData("zero")]
    [InlineData("positive")]
    [InlineData("null")]
    [InlineData("invalid")]
    public async Task R2_RAW_001_through_005_FieldPresenceIsIndependentFromValue(string state)
    {
        JsonElement? field = state switch
        {
            "absent" => null,
            "zero" => ParseJsonElement("0"),
            "positive" => ParseJsonElement("2000"),
            "null" => ParseJsonElement("null"),
            "invalid" => ParseJsonElement("\"invalid\""),
            _ => throw new ArgumentOutOfRangeException(nameof(state))
        };

        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueJson(
            OpenAIBillingResponseFixtures.UsageVariantWithCacheWriteField(field, $"raw-{state}"));
        using var http = new HttpClient(transport);
        var native = new ChatClient(
            "gpt-6-luna",
            new ApiKeyCredential("synthetic-test-key"),
            new OpenAIClientOptions
            {
                RetryPolicy = new ClientRetryPolicy(0),
                Transport = new HttpClientPipelineTransport(http)
            });

        var result = await native.CompleteChatAsync(
            [new UserChatMessage($"Synthetic raw {state}")],
            new ChatCompletionOptions(),
            TestContext.Current.CancellationToken);

        using var rawJson = JsonDocument.Parse(result.GetRawResponse().Content.ToString());
        var inputDetails = rawJson.RootElement
            .GetProperty("usage")
            .GetProperty("prompt_tokens_details");
        var exists = inputDetails.TryGetProperty("cache_write_tokens", out var value);

        Assert.Equal(state != "absent", exists);
        if (exists)
        {
            switch (state)
            {
                case "zero":
                    Assert.Equal(JsonValueKind.Number, value.ValueKind);
                    Assert.Equal(0, value.GetInt32());
                    break;
                case "positive":
                    Assert.Equal(JsonValueKind.Number, value.ValueKind);
                    Assert.Equal(2000, value.GetInt32());
                    break;
                case "null":
                    Assert.Equal(JsonValueKind.Null, value.ValueKind);
                    break;
                case "invalid":
                    Assert.Equal(JsonValueKind.String, value.ValueKind);
                    Assert.Equal("invalid", value.GetString());
                    break;
            }
        }

        using var adapterTransport = new SyntheticOpenAIBillingTransport();
        adapterTransport.EnqueueJson(
            OpenAIBillingResponseFixtures.UsageVariantWithCacheWriteField(field, $"raw-adapter-{state}"));
        using var adapterHttp = new HttpClient(adapterTransport);
        var adapterNative = new ChatClient(
            "gpt-6-luna",
            new ApiKeyCredential("synthetic-test-key"),
            new OpenAIClientOptions
            {
                RetryPolicy = new ClientRetryPolicy(0),
                Transport = new HttpClientPipelineTransport(adapterHttp)
            });
        var adapter = adapterNative.AsIChatClient();

        var response = await adapter.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(
                Microsoft.Extensions.AI.ChatRole.User,
                $"Synthetic adapter raw {state}")],
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotNull(response.RawRepresentation);
        Assert.True(response.Usage is null
            || response.Usage.AdditionalCounts is null
            || !response.Usage.AdditionalCounts.ContainsKey("cache_write_tokens"));
    }

    private static JsonElement ParseJsonElement(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    [Fact]
    public async Task META_020_064_RawRepresentationRetainsOfficialAndSyntheticJsonFieldsWithoutPromotingUnknownUsage()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueJson(OpenAIBillingResponseFixtures.CompleteUsageFixture());

        using var http = new HttpClient(transport);
        var client = new ChatClient(
            "gpt-6-luna",
            new ApiKeyCredential("synthetic-test-key"),
            new OpenAIClientOptions
            {
                RetryPolicy = new ClientRetryPolicy(0),
                Transport = new HttpClientPipelineTransport(http)
            });

        var completionResult = await client.CompleteChatAsync(
            [new UserChatMessage("Synthetic raw metadata")],
            new ChatCompletionOptions(),
            TestContext.Current.CancellationToken);
        var completion = completionResult.Value;
        using var rawJson = JsonDocument.Parse(completionResult.GetRawResponse().Content.ToString());
        var usage = rawJson.RootElement.GetProperty("usage");
        var inputDetails = usage.GetProperty("prompt_tokens_details");
        Assert.Equal(10_000, usage.GetProperty("prompt_tokens").GetInt32());
        Assert.Equal(4_000, inputDetails.GetProperty("cached_tokens").GetInt32());
        Assert.Equal(2_000, inputDetails.GetProperty("cache_write_tokens").GetInt32());
        Assert.Equal(4_000, completion.Usage.InputTokenDetails.CachedTokenCount);

        // The cache-write field is a synthetic extension, not a documented provider field.
        Assert.Null(typeof(ChatInputTokenUsageDetails).GetProperty("CacheWriteTokenCount"));
        Assert.Null(typeof(ChatTokenUsage).GetProperty("CacheWriteTokenCount"));
        Assert.Null(typeof(ChatTokenUsage).GetProperty("CacheWriteTokensDetails"));
    }

    [Fact]
    public async Task META_021_022_MissingAndExplicitNullUsageRemainNullAtSdkObjectLevel()
    {
        using var absentTransport = new SyntheticOpenAIBillingTransport();
        absentTransport.EnqueueJson(OpenAIBillingResponseFixtures.UsageVariant(null));

        using var absentHttp = new HttpClient(absentTransport);
        var absentClient = new ChatClient(
            "gpt-6-luna",
            new ApiKeyCredential("synthetic-test-key"),
            new OpenAIClientOptions
            {
                RetryPolicy = new ClientRetryPolicy(0),
                Transport = new HttpClientPipelineTransport(absentHttp)
            });

        var absentResult = await absentClient.CompleteChatAsync(
            [new UserChatMessage("Synthetic absent usage")],
            new ChatCompletionOptions(),
            TestContext.Current.CancellationToken);

        Assert.Null(absentResult.Value.Usage);

        using var explicitNullTransport = new SyntheticOpenAIBillingTransport();
        explicitNullTransport.EnqueueJson(OpenAIBillingResponseFixtures.UsageVariantExplicitNull());

        using var explicitNullHttp = new HttpClient(explicitNullTransport);
        var explicitNullClient = new ChatClient(
            "gpt-6-luna",
            new ApiKeyCredential("synthetic-test-key"),
            new OpenAIClientOptions
            {
                RetryPolicy = new ClientRetryPolicy(0),
                Transport = new HttpClientPipelineTransport(explicitNullHttp)
            });

        var explicitlyNullResult = await explicitNullClient.CompleteChatAsync(
            [new UserChatMessage("Synthetic explicit null usage")],
            new ChatCompletionOptions(),
            TestContext.Current.CancellationToken);

        Assert.Null(explicitlyNullResult.Value.Usage);
    }
}
