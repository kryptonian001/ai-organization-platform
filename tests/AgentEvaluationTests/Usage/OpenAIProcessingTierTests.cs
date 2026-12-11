using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using AI.OpenAI.Middleware;
using Microsoft.Extensions.AI;
using OpenAI;
using OpenAI.Chat;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;
using Organization.Infrastructure.Usage;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Text.Json;
using Organization.Application.Services.Financial;

using ChatMessage = Microsoft.Extensions.AI.ChatMessage;

namespace AgentEvaluationTests.Usage;

public sealed class OpenAIProcessingTierTests
{
    private static UsageTrackingChatClient CreateClient(SyntheticOpenAIResponseHandler handler, InMemoryUsageRecorder recorder)
    {
        var provider = new ChatClient("gpt-6-luna", new ApiKeyCredential("synthetic-test-key"),
            new OpenAIClientOptions { Transport = new HttpClientPipelineTransport(new HttpClient(handler)) }).AsIChatClient();
        return new UsageTrackingChatClient(new OpenAIProcessingTierChatClient(provider, "gpt-6-luna", new OutputTokenLimitPolicy(2048)),
            recorder, new UsageExecutionContext(), "CTO", "OpenAI", "gpt-6-luna",
            requestedProcessingTier: ProcessingTiers.Standard);
    }

    private static ChatMessage[] Messages() => [new ChatMessage(ChatRole.User, "Synthetic processing tier test.")];

    internal static void AssertRequest(
        string request,
        bool streaming,
        int expectedMaximumOutputTokens = 2048)
    {
        using var document = JsonDocument.Parse(request);
        var root = document.RootElement;
        Assert.Equal("gpt-6-luna", root.GetProperty("model").GetString());
        Assert.Equal("default", root.GetProperty("service_tier").GetString());
        Assert.Equal("none", root.GetProperty("reasoning_effort").GetString());
        Assert.Equal(expectedMaximumOutputTokens, root.GetProperty("max_completion_tokens").GetInt32());
        if (streaming)
        {
            Assert.True(root.GetProperty("stream").GetBoolean());
        }
    }

    [Theory]
    [InlineData("default", "Standard")]
    [InlineData("priority", "Fast")]
    [InlineData("fast", "Fast")]
    [InlineData("flex", "Unsupported:flex")]
    [InlineData(null, null)]
    public async Task FIN_OAI_001_NonStreamingTier(string? providerTier, string? expectedTier)
    {
        var handler = new SyntheticOpenAIResponseHandler([(SyntheticOpenAIResponses.Completion(providerTier), "application/json")]);
        var recorder = new InMemoryUsageRecorder();
        using var client = CreateClient(handler, recorder);
        await client.GetResponseAsync(Messages(), cancellationToken: TestContext.Current.CancellationToken);
        AssertRequest(Assert.Single(handler.Requests), streaming: false);
        var record = Assert.Single(recorder.GetRecords());
        Assert.Equal(ProcessingTiers.Standard, record.RequestedProcessingTier);
        Assert.Equal(expectedTier, record.ActualProcessingTier);
        Assert.Equal("gpt-6-luna", record.ActualModel);
        Assert.Equal(UsageExecutionStatus.Completed, record.Status);
    }

    [Theory]
    [InlineData("default", "default", "Standard")]
    [InlineData("priority", "priority", "Fast")]
    [InlineData("default", "priority", "Unsupported:ConflictingResponseTiers")]
    public async Task FIN_OAI_002_StreamingTier(string firstTier, string finalTier, string expectedTier)
    {
        var handler = new SyntheticOpenAIResponseHandler([(SyntheticOpenAIResponses.Stream(firstTier, finalTier), "text/event-stream")]);
        var recorder = new InMemoryUsageRecorder();
        using var client = CreateClient(handler, recorder);
        await foreach (var update in client.GetStreamingResponseAsync(Messages(), cancellationToken: TestContext.Current.CancellationToken))
        {
            Assert.NotNull(update);
        }
        AssertRequest(Assert.Single(handler.Requests), streaming: true);
        var record = Assert.Single(recorder.GetRecords());
        Assert.Equal(expectedTier, record.ActualProcessingTier);
        Assert.True(record.IsStreaming);
        Assert.Equal(UsageExecutionStatus.Completed, record.Status);
    }

    [Fact]
    public async Task FIN_OAI_003_ModelOverrideRejected()
    {
        var handler = new SyntheticOpenAIResponseHandler([]);
        var recorder = new InMemoryUsageRecorder();
        using var client = CreateClient(handler, recorder);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetResponseAsync(Messages(),
            new ChatOptions { ModelId = "unapproved-model" }, TestContext.Current.CancellationToken));
        Assert.Empty(handler.Requests);
        Assert.Equal(UsageExecutionStatus.Failed, Assert.Single(recorder.GetRecords()).Status);
    }

    [Fact]
    public async Task FIN_OAI_004_NativeFactoryRejected()
    {
        var handler = new SyntheticOpenAIResponseHandler([]);
        var recorder = new InMemoryUsageRecorder();
        using var client = CreateClient(handler, recorder);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetResponseAsync(Messages(),
            new ChatOptions { RawRepresentationFactory = _ => new ChatCompletionOptions() }, TestContext.Current.CancellationToken));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task FIN_OAI_005_OriginalOptionsNotMutated()
    {
        var handler = new SyntheticOpenAIResponseHandler([(SyntheticOpenAIResponses.Completion(), "application/json")]);
        var recorder = new InMemoryUsageRecorder();
        using var client = CreateClient(handler, recorder);
        var options = new ChatOptions();
        await client.GetResponseAsync(Messages(), options, TestContext.Current.CancellationToken);
        Assert.Null(options.ModelId);
        Assert.Null(options.RawRepresentationFactory);
        AssertRequest(Assert.Single(handler.Requests), streaming: false);
    }
}
