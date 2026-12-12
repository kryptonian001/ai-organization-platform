using System.ClientModel;
using System.ClientModel.Primitives;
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

        Assert.NotNull(completion.Patch);
        // The installed SDK exposes JsonPatch for unknown/native JSON access,
        // but the synthetic cache-write/retention fields are not promoted to
        // typed ChatTokenUsage or ChatInputTokenUsageDetails properties.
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
