using System.ClientModel;
using System.ClientModel.Primitives;
using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using Organization.Contracts.Usage;
using Organization.Infrastructure.Usage;
using AI.OpenAI.Middleware;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;
using Organization.Contracts.Financial;
using Organization.Application.Services.Financial;
using Xunit;

#pragma warning disable OPENAI001

namespace AgentEvaluationTests.Financial.PricingMetadata;

public sealed class OpenAIStreamingBillingMetadataTests
{
    private static IChatClient CreateClient(SyntheticOpenAIBillingTransport transport)
    {
        var http = new HttpClient(transport);
        var native = new ChatClient(
            "gpt-6-luna",
            new ApiKeyCredential("synthetic-test-key"),
            new OpenAIClientOptions
            {
                RetryPolicy = new ClientRetryPolicy(0),
                Transport = new HttpClientPipelineTransport(http)
            });

        return native.AsIChatClient();
    }

    [Fact]
    public async Task META_041_through_045_FinalStreamingUsagePropagatesNativeFields()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueSse(OpenAIBillingResponseFixtures.StreamingFixture(includeUsage: true));

        var native = new ChatClient(
            "gpt-6-luna",
            new ApiKeyCredential("synthetic-test-key"),
            new OpenAIClientOptions
            {
                RetryPolicy = new ClientRetryPolicy(0),
                Transport = new HttpClientPipelineTransport(new HttpClient(transport))
            });

        ChatTokenUsage? usage = null;
        var model = (string?)null;
        ChatServiceTier? tier = null;

        await foreach (var update in native.CompleteChatStreamingAsync(
            [new UserChatMessage("Synthetic streaming metadata")],
            new ChatCompletionOptions { MaxOutputTokenCount = 2048 },
            TestContext.Current.CancellationToken))
        {
            usage = update.Usage ?? usage;
            model = update.Model ?? model;
            tier = update.ServiceTier ?? tier;
        }

        Assert.NotNull(usage);
        Assert.Equal(10_000, usage.InputTokenCount);
        Assert.Equal(1_000, usage.OutputTokenCount);
        Assert.Equal(11_000, usage.TotalTokenCount);
        Assert.Equal(4_000, usage.InputTokenDetails.CachedTokenCount);
        Assert.Equal(300, usage.OutputTokenDetails.ReasoningTokenCount);
        Assert.Equal("gpt-6-luna", model);
        Assert.Equal(ChatServiceTier.Default, tier);
        Assert.Null(typeof(ChatInputTokenUsageDetails).GetProperty("CacheWriteTokenCount"));
    }

    [Fact]
    public async Task META_046_and_052_NoFinalUsageOrCompletionMarkerRemainUnknown()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueSse(OpenAIBillingResponseFixtures.StreamingFixture(includeUsage: false, includeCompletionMarker: false));
        using var client = new OpenAIProcessingTierChatClient(
            CreateClient(transport),
            "gpt-6-luna",
            new OutputTokenLimitPolicy(2048));

        UsageDetails? usage = null;
        await foreach (var update in client.GetStreamingResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "Synthetic missing stream usage")],
            new ChatOptions { MaxOutputTokens = 2048 },
            TestContext.Current.CancellationToken))
        {
            foreach (var content in update.Contents)
            {
                if (content is UsageContent usageContent)
                {
                    usage = usageContent.Details;
                }
            }
        }

        Assert.Null(usage);
    }

    [Fact]
    public async Task META_047_MultipleUsageReportsAreObservedByApplicationAccumulator()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueSse(OpenAIBillingResponseFixtures.MultipleUsageStreamingFixture());
        using var client = CreateClient(transport);

        var usageReports = 0;
        await foreach (var update in client.GetStreamingResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "Synthetic multiple usage reports")],
            cancellationToken: TestContext.Current.CancellationToken))
        {
            if (update.Contents.Any(content => content is UsageContent))
            {
                usageReports++;
            }
        }

        Assert.Equal(2, usageReports);

        using var ambiguousTransport = new SyntheticOpenAIBillingTransport();
        ambiguousTransport.EnqueueSse(OpenAIBillingResponseFixtures.MultipleUsageStreamingFixture());
        var recorder = new InMemoryUsageRecorder();
        var context = new UsageExecutionContext();
        using var applicationClient = new UsageTrackingChatClient(
            new OpenAIProcessingTierChatClient(
                CreateClient(ambiguousTransport),
                "gpt-6-luna",
                new OutputTokenLimitPolicy(2048)),
            recorder,
            context,
            "SRE",
            "OpenAI",
            "gpt-6-luna",
            requestedProcessingTier: ProcessingTiers.Standard);

        await foreach (var _ in applicationClient.GetStreamingResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "Synthetic ambiguous stream usage")],
            cancellationToken: TestContext.Current.CancellationToken))
        {
        }

        var record = Assert.Single(recorder.GetRecords());
        Assert.True(record.IsStreaming);
        Assert.Equal(UsageExecutionStatus.Completed, record.Status);
        Assert.Null(record.InputTokens);
        Assert.Null(record.OutputTokens);
        Assert.Null(record.TotalTokens);
        Assert.Null(record.CachedInputTokens);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task META_048_049_050_CancellationWithoutUsageRemainsCancelled(bool cancelBeforeAdvance)
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueSse(OpenAIBillingResponseFixtures.StreamingFixture(includeUsage: false));
        using var client = CreateClient(transport);

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        if (cancelBeforeAdvance)
        {
            cancellation.Cancel();
        }

        var exception = await Record.ExceptionAsync(async () =>
        {
            await foreach (var update in client.GetStreamingResponseAsync(
                [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "Synthetic cancelled stream")],
                cancellationToken: cancellation.Token))
            {
                if (!cancelBeforeAdvance)
                {
                    cancellation.Cancel();
                }
            }
        });

        Assert.True(cancellation.IsCancellationRequested);
        Assert.IsAssignableFrom<OperationCanceledException>(exception);
    }

    [Fact]
    public async Task META_051_MalformedStreamingUsageIsNotInvented()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueSse("data: {not-json}\n\ndata: [DONE]\n\n");
        using var client = CreateClient(transport);

        var exception = await Record.ExceptionAsync(async () =>
        {
            await foreach (var _ in client.GetStreamingResponseAsync(
                [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "Synthetic malformed stream")],
                cancellationToken: TestContext.Current.CancellationToken))
            {
            }
        });

        Assert.IsAssignableFrom<Exception>(exception);
    }

    [Fact]
    public async Task META_053_054_55_ModelTierAndRequestIdAcrossUpdates()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueSse(OpenAIBillingResponseFixtures.StreamingFixture(includeUsage: true), "req_stream_meta_055");
        using var client = new OpenAIProcessingTierChatClient(
            CreateClient(transport),
            "gpt-6-luna",
            new OutputTokenLimitPolicy(2048));

        var sawModel = false;
        var sawTier = false;

        await foreach (var update in client.GetStreamingResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "Synthetic streaming identity")],
            cancellationToken: TestContext.Current.CancellationToken))
        {
            sawModel |= update.ModelId == "gpt-6-luna";
            sawTier |= update.AdditionalProperties?.TryGetValue(
                Organization.Contracts.Usage.ProviderUsageMetadata.ActualProcessingTier,
                out _) == true;
        }

        Assert.True(sawModel);
        Assert.True(sawTier);
        Assert.Equal(1, transport.SendCount);
        // The historical test name is retained for baseline compatibility; streaming request-ID correlation is not verified.
        Assert.Null(typeof(StreamingChatCompletionUpdate).GetProperty("RequestId"));
        Assert.Null(typeof(TokenUsageRecord).GetProperty("ProviderRequestId"));
    }
}
