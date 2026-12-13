using System.ClientModel;
using System.ClientModel.Primitives;
using AgentEvaluationTests.Infrastructure;
using AI.OpenAI.Middleware;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;
using Organization.Application.Services.Financial;
using Xunit;

namespace AgentEvaluationTests.Financial.PricingMetadata;

public sealed class OpenAIChatClientBillingMetadataTests
{
    private static IChatClient CreateClient(SyntheticOpenAIBillingTransport transport)
    {
        var http = new HttpClient(transport);
        var options = new OpenAIClientOptions
        {
            RetryPolicy = new ClientRetryPolicy(0),
            Transport = new HttpClientPipelineTransport(http)
        };

        var native = new ChatClient(
            "gpt-6-luna",
            new ApiKeyCredential("synthetic-test-key"),
            options);

        return native.AsIChatClient();
    }

    [Fact]
    public async Task META_012_013_014_015_016_018_019_020_EndToEndAdapterPropagation()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueJson(OpenAIBillingResponseFixtures.CompleteUsageFixture(), requestId: "req_adapter_meta");
        using var client = new OpenAIProcessingTierChatClient(
            CreateClient(transport),
            "gpt-6-luna",
            new OutputTokenLimitPolicy(2048));

        var response = await client.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "Synthetic adapter metadata")],
            new ChatOptions { MaxOutputTokens = 2048 },
            TestContext.Current.CancellationToken);

        Assert.Equal("gpt-6-luna", response.ModelId);
        Assert.NotNull(response.Usage);
        Assert.Equal(10_000, response.Usage.InputTokenCount);
        Assert.Equal(1_000, response.Usage.OutputTokenCount);
        Assert.Equal(11_000, response.Usage.TotalTokenCount);
        Assert.Equal(4_000, response.Usage.CachedInputTokenCount);
        Assert.Equal(300, response.Usage.ReasoningTokenCount);
        Assert.True(response.Usage.AdditionalCounts is null
            || (!response.Usage.AdditionalCounts.ContainsKey("cache_write_tokens")
                && !response.Usage.AdditionalCounts.ContainsKey("ttl_30m_tokens")
                && !response.Usage.AdditionalCounts.ContainsKey("ttl_12h_tokens")));
        Assert.NotNull(response.AdditionalProperties);
        Assert.True(response.AdditionalProperties.TryGetValue("Organization.ActualProcessingTier", out var tier));
        Assert.Equal(ProcessingTiers.Standard, tier);
        Assert.IsType<OpenAI.Chat.ChatCompletion>(response.RawRepresentation);
        Assert.NotNull(response.RawRepresentation);
    }

    [Fact]
    public async Task R1_DirectAdapterWithoutHeaderDoesNotFabricateProviderRequestId()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.SetRawResponseFactory((_, _, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent(OpenAIBillingResponseFixtures.CompleteUsageFixture(), System.Text.Encoding.UTF8, "application/json")
        }));
        using var client = new OpenAIProcessingTierChatClient(CreateClient(transport), "gpt-6-luna", new OutputTokenLimitPolicy(2048));
        var response = await client.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "Synthetic direct adapter")],
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(1, transport.SendCount);
        Assert.NotNull(response.AdditionalProperties);
        Assert.False(response.AdditionalProperties.ContainsKey(ProviderUsageMetadata.ProviderRequestId));
        Assert.Equal("chatcmpl-billing-meta-001", response.AdditionalProperties[ProviderUsageMetadata.ProviderCompletionId]);
    }

    [Theory]
    [InlineData("absent")]
    [InlineData("null")]
    [InlineData("missing-cached")]
    [InlineData("zero-cached")]
    [InlineData("missing-reasoning")]
    [InlineData("zero-reasoning")]
    [InlineData("negative")]
    [InlineData("inconsistent-total")]
    [InlineData("unsupported-model")]
    [InlineData("unsupported-tier")]
    public async Task META_021_through_040_MissingAndMalformedAdapterUsageStaysObservable(string scenario)
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        object? usage = scenario switch
        {
            "absent" or "null" or "unsupported-model" or "unsupported-tier" => null,
            "missing-cached" => new { prompt_tokens = 10_000, completion_tokens = 1_000, total_tokens = 11_000 },
            "zero-cached" => new { prompt_tokens = 10_000, completion_tokens = 1_000, total_tokens = 11_000, prompt_tokens_details = new { cached_tokens = 0 } },
            "missing-reasoning" => new { prompt_tokens = 10_000, completion_tokens = 1_000, total_tokens = 11_000 },
            "zero-reasoning" => new { prompt_tokens = 10_000, completion_tokens = 1_000, total_tokens = 11_000, completion_tokens_details = new { reasoning_tokens = 0 } },
            "negative" => new { prompt_tokens = -1, completion_tokens = -1, total_tokens = -2 },
            "inconsistent-total" => new { prompt_tokens = 10, completion_tokens = 1, total_tokens = 99 },
            _ => null
        };

        string body;
        if (scenario is "unsupported-model")
        {
            body = OpenAIBillingResponseFixtures.UsageVariant(usage, model: "unsupported-synthetic-model");
        }
        else if (scenario is "unsupported-tier")
        {
            body = OpenAIBillingResponseFixtures.UsageVariant(usage, serviceTier: "unsupported-tier");
        }
        else if (scenario is "null")
        {
            body = OpenAIBillingResponseFixtures.UsageVariantExplicitNull();
        }
        else if (usage is null)
        {
            body = OpenAIBillingResponseFixtures.UsageVariant(null);
        }
        else
        {
            body = OpenAIBillingResponseFixtures.UsageVariant(usage);
        }

        transport.EnqueueJson(body);
        using var client = CreateClient(transport);

        var response = await client.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "Synthetic adapter variant")],
            cancellationToken: TestContext.Current.CancellationToken);

        switch (scenario)
        {
            case "absent":
            case "null":
            case "unsupported-model":
            case "unsupported-tier":
                Assert.True(response.Usage is null || response.Usage.InputTokenCount is null);
                break;
            case "missing-cached":
                Assert.NotNull(response.Usage);
                Assert.Equal(10_000, response.Usage.InputTokenCount);
                Assert.Null(response.Usage.CachedInputTokenCount);
                break;
            case "zero-cached":
                Assert.NotNull(response.Usage);
                Assert.Equal(0, response.Usage.CachedInputTokenCount);
                break;
            case "missing-reasoning":
                Assert.NotNull(response.Usage);
                Assert.Equal(1_000, response.Usage.OutputTokenCount);
                Assert.Null(response.Usage.ReasoningTokenCount);
                break;
            case "zero-reasoning":
                Assert.NotNull(response.Usage);
                Assert.Equal(0, response.Usage.ReasoningTokenCount);
                break;
            case "negative":
                Assert.NotNull(response.Usage);
                Assert.Equal(-1, response.Usage.InputTokenCount);
                Assert.Equal(-1, response.Usage.OutputTokenCount);
                Assert.Equal(-2, response.Usage.TotalTokenCount);
                break;
            case "inconsistent-total":
                Assert.NotNull(response.Usage);
                Assert.Equal(10, response.Usage.InputTokenCount);
                Assert.Equal(1, response.Usage.OutputTokenCount);
                Assert.Equal(99, response.Usage.TotalTokenCount);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scenario));
        }

        Assert.NotNull(response.RawRepresentation);
    }

    [Theory]
    [InlineData("missing-model")]
    [InlineData("missing-tier")]
    [InlineData("unsupported-model")]
    [InlineData("unsupported-tier")]
    public async Task R2_005_IdentityIsObservedNotInferred(string scenario)
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        var body = scenario switch
        {
            "missing-model" =>
                OpenAIBillingResponseFixtures.IdentityVariant(false, true, null, "default"),
            "missing-tier" =>
                OpenAIBillingResponseFixtures.IdentityVariant(true, false, "gpt-6-luna", null),
            "unsupported-model" =>
                OpenAIBillingResponseFixtures.IdentityVariant(true, true, "unsupported-synthetic-model", "default"),
            "unsupported-tier" =>
                OpenAIBillingResponseFixtures.IdentityVariant(true, true, "gpt-6-luna", "unsupported-tier"),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
        transport.EnqueueJson(body);
        using var client = new OpenAIProcessingTierChatClient(
            CreateClient(transport),
            "gpt-6-luna",
            new OutputTokenLimitPolicy(2048));

        var response = await client.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(
                Microsoft.Extensions.AI.ChatRole.User,
                "Synthetic identity variant")],
            new ChatOptions { MaxOutputTokens = 2048 },
            TestContext.Current.CancellationToken);

        if (scenario == "missing-model")
        {
            Assert.Null(response.ModelId);
        }
        else if (scenario == "unsupported-model")
        {
            Assert.Equal("unsupported-synthetic-model", response.ModelId);
        }
        else
        {
            Assert.Equal("gpt-6-luna", response.ModelId);
        }

        if (scenario == "missing-tier")
        {
            Assert.True(response.AdditionalProperties is null
                || !response.AdditionalProperties.TryGetValue(
                    "Organization.ActualProcessingTier",
                    out _));
        }
        else if (scenario == "unsupported-tier")
        {
            Assert.NotNull(response.AdditionalProperties);
            Assert.True(response.AdditionalProperties.TryGetValue(
                "Organization.ActualProcessingTier",
                out var tier));
            Assert.Equal("Unsupported:unsupported-tier", tier);
        }
        else
        {
            Assert.NotNull(response.AdditionalProperties);
            Assert.True(response.AdditionalProperties.TryGetValue(
                "Organization.ActualProcessingTier",
                out var tier));
            Assert.Equal(ProcessingTiers.Standard, tier);
        }
    }

    [Fact]
    public async Task META_017_CacheWriteDoesNotPropagateThroughUsageDetails()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueJson(OpenAIBillingResponseFixtures.CompleteUsageFixture());
        using var client = CreateClient(transport);

        var response = await client.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "Synthetic cache write adapter")],
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotNull(response.Usage);
        Assert.True(response.Usage.AdditionalCounts is null
            || (!response.Usage.AdditionalCounts.ContainsKey("cache_write_tokens")
                && !response.Usage.AdditionalCounts.ContainsKey("ttl_30m_tokens")
                && !response.Usage.AdditionalCounts.ContainsKey("ttl_12h_tokens")));
    }
}
