using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using AgentEvaluationTests.Infrastructure;
using OpenAI;
using OpenAI.Chat;
using Xunit;

#pragma warning disable OPENAI001
#pragma warning disable SCME0001

namespace AgentEvaluationTests.Financial.PricingMetadata;

public sealed class OpenAISdkBillingMetadataTests
{
    private static ChatClient CreateClient(SyntheticOpenAIBillingTransport transport)
    {
        var http = new HttpClient(transport);
        var options = new OpenAIClientOptions
        {
            RetryPolicy = new ClientRetryPolicy(0),
            Transport = new HttpClientPipelineTransport(http)
        };

        return new ChatClient("gpt-6-luna", new ApiKeyCredential("synthetic-test-key"), options);
    }

    [Fact]
    public async Task META_001_002_003_004_005_006_007_NativeUsageAndIdentityDeserialize()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueJson(OpenAIBillingResponseFixtures.CompleteUsageFixture());
        var client = CreateClient(transport);

        var completionResult = await client.CompleteChatAsync(
            [new UserChatMessage("Synthetic billing metadata")],
            new ChatCompletionOptions { MaxOutputTokenCount = 2048 },
            TestContext.Current.CancellationToken);
        var completion = completionResult.Value;

        Assert.Equal(10_000, completion.Usage.InputTokenCount);
        Assert.Equal(1_000, completion.Usage.OutputTokenCount);
        Assert.Equal(11_000, completion.Usage.TotalTokenCount);
        Assert.Equal(4_000, completion.Usage.InputTokenDetails.CachedTokenCount);
        Assert.Equal(300, completion.Usage.OutputTokenDetails.ReasoningTokenCount);
        Assert.Equal("gpt-6-luna", completion.Model);
        Assert.Equal(ChatServiceTier.Default, completion.ServiceTier);
    }

    [Fact]
    public async Task META_008_RequestIdIsTransportHeaderNotTypedChatProperty()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueJson(OpenAIBillingResponseFixtures.CompleteUsageFixture(), requestId: "req_meta_008");
        var client = CreateClient(transport);

        var completionResult = await client.CompleteChatAsync(
            [new UserChatMessage("Synthetic request ID")],
            new ChatCompletionOptions(),
            TestContext.Current.CancellationToken);
        var completion = completionResult.Value;

        Assert.NotNull(completion);
        Assert.Equal(1, transport.SendCount);
        Assert.Null(typeof(ChatCompletion).GetProperty("RequestId"));
        var rawResponse = completionResult.GetRawResponse();
        Assert.Equal(HttpStatusCode.OK, (HttpStatusCode)rawResponse.Status);
        Assert.True(rawResponse.Headers.TryGetValue("x-request-id", out var requestId));
        Assert.Equal("req_meta_008", requestId);
    }

    [Fact]
    public async Task META_009_010_CacheWritePropertiesAreNotNativeChatProperties()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueJson(OpenAIBillingResponseFixtures.CompleteUsageFixture());
        var client = CreateClient(transport);

        var completionResult = await client.CompleteChatAsync(
            [new UserChatMessage("Synthetic cache write")],
            new ChatCompletionOptions(),
            TestContext.Current.CancellationToken);
        var completion = completionResult.Value;

        Assert.NotNull(completion.Usage);
        Assert.Null(typeof(ChatInputTokenUsageDetails).GetProperty("CacheWriteTokenCount"));
        Assert.Null(typeof(ChatTokenUsage).GetProperty("CacheWriteTokenCount"));
        Assert.Null(typeof(ChatTokenUsage).GetProperty("CacheWriteTokensDetails"));
    }

    [Theory]
    [InlineData("MissingUsage", null)]
    [InlineData("CachedAbsent", 23)]
    [InlineData("CachedZero", 24)]
    [InlineData("ReasoningAbsent", 27)]
    [InlineData("ReasoningZero", 28)]
    [InlineData("Negative", 31)]
    [InlineData("CachedExceedsInput", 33)]
    [InlineData("ReasoningExceedsOutput", 35)]
    [InlineData("InconsistentTotal", 36)]
    [InlineData("UnsupportedModel", 39)]
    [InlineData("UnsupportedTier", 40)]
    public async Task META_011_and_021_through_040_MissingMalformedAndUnsupportedUsageIsObserved(
        string scenario,
        int? _)
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        string body = scenario switch
        {
            "MissingUsage" => OpenAIBillingResponseFixtures.UsageVariant(null),
            "CachedAbsent" => OpenAIBillingResponseFixtures.UsageVariant(new
            {
                prompt_tokens = 10_000,
                completion_tokens = 1_000,
                total_tokens = 11_000
            }),
            "CachedZero" => OpenAIBillingResponseFixtures.UsageVariant(new
            {
                prompt_tokens = 10_000,
                completion_tokens = 1_000,
                total_tokens = 11_000,
                prompt_tokens_details = new { cached_tokens = 0 }
            }),
            "ReasoningAbsent" => OpenAIBillingResponseFixtures.UsageVariant(new
            {
                prompt_tokens = 10_000,
                completion_tokens = 1_000,
                total_tokens = 11_000
            }),
            "ReasoningZero" => OpenAIBillingResponseFixtures.UsageVariant(new
            {
                prompt_tokens = 10_000,
                completion_tokens = 1_000,
                total_tokens = 11_000,
                completion_tokens_details = new { reasoning_tokens = 0 }
            }),
            "Negative" => OpenAIBillingResponseFixtures.UsageVariant(new
            {
                prompt_tokens = -1,
                completion_tokens = -1,
                total_tokens = -2
            }),
            "CachedExceedsInput" => OpenAIBillingResponseFixtures.UsageVariant(new
            {
                prompt_tokens = 10,
                completion_tokens = 1,
                total_tokens = 11,
                prompt_tokens_details = new { cached_tokens = 11 }
            }),
            "ReasoningExceedsOutput" => OpenAIBillingResponseFixtures.UsageVariant(new
            {
                prompt_tokens = 10,
                completion_tokens = 1,
                total_tokens = 11,
                completion_tokens_details = new { reasoning_tokens = 2 }
            }),
            "InconsistentTotal" => OpenAIBillingResponseFixtures.UsageVariant(new
            {
                prompt_tokens = 10,
                completion_tokens = 1,
                total_tokens = 99
            }),
            "UnsupportedModel" => OpenAIBillingResponseFixtures.UsageVariant(new
            {
                prompt_tokens = 10,
                completion_tokens = 1,
                total_tokens = 11
            }, model: "unsupported-synthetic-model"),
            "UnsupportedTier" => OpenAIBillingResponseFixtures.UsageVariant(new
            {
                prompt_tokens = 10,
                completion_tokens = 1,
                total_tokens = 11
            }, serviceTier: "unsupported-tier"),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };

        transport.EnqueueJson(body);
        var client = CreateClient(transport);

        ChatCompletion completion;
        try
        {
            var completionResult = await client.CompleteChatAsync(
                [new UserChatMessage("Synthetic missing usage")],
                new ChatCompletionOptions(),
                TestContext.Current.CancellationToken);
            completion = completionResult.Value;
        }
        catch (Exception exception) when (
            exception is ClientResultException)
        {
            Assert.Equal("UnsupportedTier", scenario);
            Assert.IsType<ClientResultException>(exception);
            return;
        }

        Assert.NotNull(completion);

        switch (scenario)
        {
            case "MissingUsage":
                Assert.Null(completion.Usage);
                break;
            case "CachedAbsent":
                Assert.NotNull(completion.Usage);
                Assert.Equal(10_000, completion.Usage.InputTokenCount);
                Assert.Null(completion.Usage.InputTokenDetails);
                break;
            case "CachedZero":
                Assert.NotNull(completion.Usage);
                Assert.Equal(0, completion.Usage.InputTokenDetails.CachedTokenCount);
                break;
            case "ReasoningAbsent":
                Assert.NotNull(completion.Usage);
                Assert.Null(completion.Usage.OutputTokenDetails);
                break;
            case "ReasoningZero":
                Assert.NotNull(completion.Usage);
                Assert.Equal(0, completion.Usage.OutputTokenDetails.ReasoningTokenCount);
                break;
            case "Negative":
                Assert.NotNull(completion.Usage);
                Assert.Equal(-1, completion.Usage.InputTokenCount);
                Assert.Equal(-1, completion.Usage.OutputTokenCount);
                Assert.Equal(-2, completion.Usage.TotalTokenCount);
                break;
            case "CachedExceedsInput":
                Assert.NotNull(completion.Usage);
                Assert.Equal(10, completion.Usage.InputTokenCount);
                Assert.Equal(11, completion.Usage.InputTokenDetails.CachedTokenCount);
                break;
            case "ReasoningExceedsOutput":
                Assert.NotNull(completion.Usage);
                Assert.Equal(1, completion.Usage.OutputTokenCount);
                Assert.Equal(2, completion.Usage.OutputTokenDetails.ReasoningTokenCount);
                break;
            case "InconsistentTotal":
                Assert.NotNull(completion.Usage);
                Assert.Equal(10, completion.Usage.InputTokenCount);
                Assert.Equal(1, completion.Usage.OutputTokenCount);
                Assert.Equal(99, completion.Usage.TotalTokenCount);
                break;
            case "UnsupportedModel":
                Assert.Equal("unsupported-synthetic-model", completion.Model);
                break;
            case "UnsupportedTier":
                Assert.NotNull(completion.ServiceTier);
                Assert.Equal("unsupported-tier", completion.ServiceTier.ToString(), ignoreCase: true);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scenario));
        }
    }

    [Fact]
    public async Task META_032_and_037_LargeAndMalformedNumericValuesAreObserved()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueJson(OpenAIBillingResponseFixtures.UsageVariant(new
        {
            prompt_tokens = 9_223_372_036_854_775_807L,
            completion_tokens = 1,
            total_tokens = 9_223_372_036_854_775_808L
        }));

        var client = CreateClient(transport);
        var exception = await Record.ExceptionAsync(async () =>
            await client.CompleteChatAsync(
                [new UserChatMessage("Synthetic large usage")],
                new ChatCompletionOptions(),
                TestContext.Current.CancellationToken));

        Assert.IsType<FormatException>(exception);

        using var malformedTransport = new SyntheticOpenAIBillingTransport();
        malformedTransport.EnqueueJson(
            OpenAIBillingResponseFixtures.CompleteUsageWithMalformedProperty("not-a-number"));
        var malformedClient = CreateClient(malformedTransport);
        var malformedException = await Record.ExceptionAsync(async () =>
            await malformedClient.CompleteChatAsync(
                [new UserChatMessage("Synthetic malformed usage")],
                new ChatCompletionOptions(),
                TestContext.Current.CancellationToken));

        Assert.IsType<InvalidOperationException>(malformedException);
    }
}
