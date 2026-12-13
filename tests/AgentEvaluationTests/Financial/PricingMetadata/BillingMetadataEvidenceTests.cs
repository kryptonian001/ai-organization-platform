using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using Microsoft.Extensions.AI;
using Moq;
using Organization.Application.Interfaces.Security;
using Organization.Application.Interfaces.Usage;
using Organization.Application.Services.Financial;
using Organization.Contracts.Usage;
using Organization.Infrastructure.Usage;

namespace AgentEvaluationTests.Financial.PricingMetadata;

public sealed class BillingMetadataEvidenceTests
{
    private static readonly ChatMessage[] Messages = [new(ChatRole.User, "Synthetic evidence")];

    private static async Task<TokenUsageRecord> RecordAsync(UsageDetails? usage, string? model = "reported-model", string? tier = "Fast")
    {
        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, "Synthetic"))
        {
            ModelId = model,
            Usage = usage,
            AdditionalProperties = new AdditionalPropertiesDictionary()
        };
        if (tier is not null)
            response.AdditionalProperties[ProviderUsageMetadata.ActualProcessingTier] = tier;
        var inner = new Mock<IChatClient>();
        inner.Setup(client => client.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(response);
        var recorder = new InMemoryUsageRecorder();
        using var client = new UsageTrackingChatClient(inner.Object, recorder, new UsageExecutionContext(),
            "CTO", "OpenAI", "requested-model", requestedProcessingTier: "Standard");
        await client.GetResponseAsync(Messages, cancellationToken: TestContext.Current.CancellationToken);
        inner.Verify(x => x.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()), Times.Once);
        return Assert.Single(recorder.GetRecords());
    }

    [Theory]
    [InlineData("reported-model", "Fast")]
    [InlineData(null, "Fast")]
    [InlineData("reported-model", null)]
    public async Task R1_RequestedAndReportedIdentitiesRemainIndependent(string? model, string? tier)
    {
        var record = await RecordAsync(null, model, tier);
        Assert.Equal("requested-model", record.RequestedModel);
        Assert.Equal("Standard", record.RequestedProcessingTier);
        Assert.Equal(model, record.ActualModel);
        Assert.Equal(tier, record.ActualProcessingTier);
        Assert.Equal(BillingEvidenceStatus.Missing, record.MetadataEvidence?.MetadataStatus);
        Assert.False(record.HasUsageData);
    }

    [Fact]
    public async Task R1_RecordedEvidenceSurvivesResponseMutationAndClientDisposal()
    {
        var usage = new UsageDetails { InputTokenCount = 10, OutputTokenCount = 5, TotalTokenCount = 15, CachedInputTokenCount = 2, ReasoningTokenCount = 1 };
        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, "Synthetic"))
        {
            ModelId = "reported-model",
            Usage = usage,
            AdditionalProperties = new AdditionalPropertiesDictionary { [ProviderUsageMetadata.ActualProcessingTier] = "Fast" }
        };
        var inner = new Mock<IChatClient>();
        inner.Setup(client => client.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>())).ReturnsAsync(response);
        var recorder = new InMemoryUsageRecorder();
        using (var client = new UsageTrackingChatClient(inner.Object, recorder, new UsageExecutionContext(), "CTO", "OpenAI", "requested-model"))
            await client.GetResponseAsync(Messages, cancellationToken: TestContext.Current.CancellationToken);
        usage.InputTokenCount = 999;
        response.ModelId = "changed";
        response.AdditionalProperties[ProviderUsageMetadata.ActualProcessingTier] = "changed";
        response.Usage = null;
        var record = Assert.Single(recorder.GetRecords());
        Assert.Equal(10, record.InputTokens);
        Assert.Equal(2, record.CachedInputTokens);
        Assert.Equal("reported-model", record.ActualModel);
        Assert.Equal("Fast", record.ActualProcessingTier);
        Assert.Equal(10, record.MetadataEvidence?.Input?.Value);
        Assert.Equal(BillingEvidenceStatus.Available, record.MetadataEvidence?.MetadataStatus);
    }

    [Fact]
    public async Task R1_ExplicitZerosAreAvailableAndMissingValuesStayUnknown()
    {
        var record = await RecordAsync(new UsageDetails
        {
            InputTokenCount = 0, OutputTokenCount = 0, TotalTokenCount = 0,
            CachedInputTokenCount = 0, ReasoningTokenCount = 0
        });
        var evidence = Assert.IsType<BillingMetadataEvidence>(record.MetadataEvidence);
        Assert.Equal(BillingEvidenceStatus.Available, evidence.MetadataStatus);
        Assert.Equal(BillingEvidenceSource.MicrosoftExtensionsAi, evidence.Source);
        foreach (var item in new[] { evidence.Input, evidence.Output, evidence.Total, evidence.CachedInput, evidence.Reasoning })
        {
            Assert.NotNull(item);
            Assert.Equal(0, item.Value);
            Assert.Equal(BillingEvidenceStatus.Available, item.Status);
        }
        Assert.Equal(BillingEvidenceStatus.Unsupported, evidence.CacheWrite?.Status);
        Assert.Null(record.CacheWriteTokens);
        var missing = await RecordAsync(null);
        Assert.Null(missing.InputTokens);
        Assert.Equal(BillingEvidenceStatus.Missing, missing.MetadataEvidence?.MetadataStatus);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task R1_ZeroAndRepeatedIdenticalStreamingUsageRemainDistinguishable(int reports)
    {
        async IAsyncEnumerable<ChatResponseUpdate> Updates()
        {
            for (var index = 0; index < reports; index++)
            {
                yield return new ChatResponseUpdate { Contents = [new UsageContent(new UsageDetails
                {
                    InputTokenCount = 0, OutputTokenCount = 0, TotalTokenCount = 0,
                    CachedInputTokenCount = 0, ReasoningTokenCount = 0
                })] };
                await Task.Yield();
            }
        }
        var inner = new Mock<IChatClient>();
        inner.Setup(client => client.GetStreamingResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()))
            .Returns(Updates());
        var recorder = new InMemoryUsageRecorder();
        using var client = new UsageTrackingChatClient(inner.Object, recorder, new UsageExecutionContext(), "CTO", "OpenAI", "model");
        await foreach (var _ in client.GetStreamingResponseAsync(Messages, cancellationToken: TestContext.Current.CancellationToken)) { }
        var record = Assert.Single(recorder.GetRecords());
        Assert.Equal(UsageExecutionStatus.Completed, record.Status);
        Assert.Equal(BillingEvidenceStatus.Unavailable, record.MetadataEvidence?.StreamingTerminalStatus);
        if (reports == 1)
        {
            Assert.Equal(0, record.InputTokens); Assert.Equal(0, record.OutputTokens);
            Assert.Equal(0, record.CachedInputTokens); Assert.Equal(0, record.ReasoningTokens);
            Assert.Equal(BillingEvidenceStatus.Available, record.MetadataEvidence?.MetadataStatus);
        }
        else
        {
            Assert.Null(record.InputTokens); Assert.False(record.HasUsageData);
            Assert.Equal(BillingEvidenceStatus.Ambiguous, record.MetadataEvidence?.MetadataStatus);
        }
    }

    [Fact]
    public async Task R1_ObservedStreamingUsageSurvivesLaterProviderFailure()
    {
        var failure = new InvalidOperationException("synthetic failure after usage");
        async IAsyncEnumerable<ChatResponseUpdate> Updates()
        {
            yield return new ChatResponseUpdate { ModelId = "reported-model", Contents = [new UsageContent(new UsageDetails
            {
                InputTokenCount = 10, OutputTokenCount = 5, TotalTokenCount = 15, CachedInputTokenCount = 2, ReasoningTokenCount = 1
            })] };
            await Task.Yield();
            throw failure;
        }
        var inner = new Mock<IChatClient>();
        inner.Setup(client => client.GetStreamingResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>())).Returns(Updates());
        var recorder = new InMemoryUsageRecorder();
        using var client = new UsageTrackingChatClient(inner.Object, recorder, new UsageExecutionContext(), "CTO", "OpenAI", "model");
        var observed = await Record.ExceptionAsync(async () =>
        {
            await foreach (var _ in client.GetStreamingResponseAsync(Messages, cancellationToken: TestContext.Current.CancellationToken)) { }
        });
        Assert.Same(failure, observed);
        var record = Assert.Single(recorder.GetRecords());
        Assert.Equal(UsageExecutionStatus.Failed, record.Status);
        Assert.Equal("reported-model", record.ActualModel);
        Assert.Equal(10, record.InputTokens); Assert.Equal(5, record.OutputTokens); Assert.Equal(15, record.TotalTokens);
        Assert.Equal(2, record.CachedInputTokens); Assert.Equal(1, record.ReasoningTokens);
        Assert.Equal(BillingEvidenceStatus.Available, record.MetadataEvidence?.MetadataStatus);
        Assert.Equal(BillingEvidenceStatus.Unavailable, record.MetadataEvidence?.StreamingTerminalStatus);
    }

    [Theory]
    [InlineData("input")]
    [InlineData("output")]
    [InlineData("total")]
    [InlineData("cached")]
    [InlineData("reasoning")]
    public async Task R1_NegativeCountsAreInvalidAndIndependentFieldsSurvive(string field)
    {
        var usage = new UsageDetails { InputTokenCount = 10, OutputTokenCount = 5, TotalTokenCount = 15, CachedInputTokenCount = 2, ReasoningTokenCount = 1 };
        switch (field)
        {
            case "input": usage.InputTokenCount = -1; usage.TotalTokenCount = null; usage.CachedInputTokenCount = null; break;
            case "output": usage.OutputTokenCount = -1; usage.TotalTokenCount = null; usage.ReasoningTokenCount = null; break;
            case "total": usage.TotalTokenCount = -1; usage.InputTokenCount = null; break;
            case "cached": usage.CachedInputTokenCount = -1; break;
            case "reasoning": usage.ReasoningTokenCount = -1; break;
            default: throw new ArgumentOutOfRangeException(nameof(field));
        }
        var record = await RecordAsync(usage);
        var evidence = Assert.IsType<BillingMetadataEvidence>(record.MetadataEvidence);
        var invalid = field switch
        {
            "input" => evidence.Input, "output" => evidence.Output, "total" => evidence.Total,
            "cached" => evidence.CachedInput, "reasoning" => evidence.Reasoning,
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        };
        Assert.Equal(-1, invalid?.Value);
        Assert.Equal(BillingEvidenceStatus.Invalid, invalid?.Status);
        Assert.Equal(BillingEvidenceStatus.Invalid, evidence.MetadataStatus);
        Assert.Equal("reported-model", record.ActualModel);
        Assert.Equal("Fast", record.ActualProcessingTier);
        if (field != "output")
        {
            Assert.Equal(5, record.OutputTokens);
            Assert.Equal(BillingEvidenceStatus.Available, evidence.Output?.Status);
        }
        else
        {
            Assert.Equal(10, record.InputTokens);
            Assert.Equal(BillingEvidenceStatus.Available, evidence.Input?.Status);
        }
    }

    [Theory]
    [InlineData("cached")]
    [InlineData("reasoning")]
    [InlineData("total")]
    [InlineData("overflow")]
    public async Task R1_InconsistentAndOverflowUsageCannotBecomeValidEvidence(string scenario)
    {
        var usage = scenario switch
        {
            "cached" => new UsageDetails { InputTokenCount = 10, OutputTokenCount = 5, TotalTokenCount = 15, CachedInputTokenCount = 11 },
            "reasoning" => new UsageDetails { InputTokenCount = 10, OutputTokenCount = 5, TotalTokenCount = 15, ReasoningTokenCount = 6 },
            "total" => new UsageDetails { InputTokenCount = 10, OutputTokenCount = 5, TotalTokenCount = 99 },
            "overflow" => new UsageDetails { InputTokenCount = long.MaxValue, OutputTokenCount = 1, TotalTokenCount = long.MaxValue },
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
        var record = await RecordAsync(usage);
        var evidence = Assert.IsType<BillingMetadataEvidence>(record.MetadataEvidence);
        Assert.Equal(BillingEvidenceStatus.Inconsistent, evidence.MetadataStatus);
        if (scenario == "cached") Assert.Equal(BillingEvidenceStatus.Inconsistent, evidence.CachedInput?.Status);
        if (scenario == "reasoning") Assert.Equal(BillingEvidenceStatus.Inconsistent, evidence.Reasoning?.Status);
        Assert.Equal(BillingEvidenceStatus.Available, evidence.Input?.Status);
        Assert.Equal(BillingEvidenceStatus.Available, evidence.Output?.Status);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task R1_MetadataExtractionFailureDoesNotMaskPrimaryException(bool streaming, bool cancellation)
    {
        Exception original = cancellation ? new OperationCanceledException("synthetic cancellation") : new InvalidOperationException("synthetic provider failure");
        async IAsyncEnumerable<ChatResponseUpdate> FailingStream()
        {
            await Task.Yield();
            if (original is not null) throw original;
            yield break;
        }
        var inner = new Mock<IChatClient>();
        inner.Setup(client => client.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>())).ThrowsAsync(original);
        inner.Setup(client => client.GetStreamingResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>())).Returns(FailingStream());
        var authorization = new Mock<IProviderRequestAuthorizationContext>();
        authorization.Setup(context => context.BeginScope(It.IsAny<Organization.Contracts.Security.ProviderRequestAuthorization>())).Returns(Mock.Of<IDisposable>());
        var metadata = authorization.As<IProviderResponseMetadataContext>();
        string? request = null; string? completion = null;
        metadata.Setup(context => context.TryGetProviderResponseMetadata(It.IsAny<Guid>(), out request, out completion)).Throws(new InvalidOperationException("synthetic extraction failure"));
        var recorder = new InMemoryUsageRecorder();
        using var client = new UsageTrackingChatClient(inner.Object, recorder, new UsageExecutionContext(), "CTO", "OpenAI", "gpt-6-luna",
            requestedProcessingTier: "Standard", authorizationContext: authorization.Object, outputTokenLimitPolicy: new OutputTokenLimitPolicy(2048),
            timeProvider: TimeProvider.System, requestPolicy: SyntheticRequestPolicy.Create(), policyEvaluator: SyntheticRequestPolicy.CreateEvaluator());
        var observed = await Record.ExceptionAsync(async () =>
        {
            if (streaming)
            {
                await foreach (var _ in client.GetStreamingResponseAsync(Messages, cancellationToken: TestContext.Current.CancellationToken)) { }
            }
            else await client.GetResponseAsync(Messages, cancellationToken: TestContext.Current.CancellationToken);
        });
        Assert.Same(original, observed);
        var record = Assert.Single(recorder.GetRecords());
        Assert.Equal(cancellation ? UsageExecutionStatus.Cancelled : UsageExecutionStatus.Failed, record.Status);
        Assert.Equal(streaming, record.IsStreaming);
        Assert.Null(record.ProviderRequestId);
        metadata.Verify(context => context.TryGetProviderResponseMetadata(It.IsAny<Guid>(), out request, out completion), Times.Once);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task R1_RecorderFailureDoesNotMaskProviderExceptionOrCancellation(bool cancellation)
    {
        Exception original = cancellation ? new OperationCanceledException("synthetic cancellation") : new InvalidOperationException("synthetic failure");
        var inner = new Mock<IChatClient>();
        inner.Setup(client => client.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(original);
        var recorder = new Mock<IUsageRecorder>();
        recorder.Setup(r => r.Record(It.IsAny<TokenUsageRecord>())).Throws(new InvalidOperationException("synthetic recorder failure"));
        using var client = new UsageTrackingChatClient(inner.Object, recorder.Object, new UsageExecutionContext(), "CTO", "OpenAI", "model");
        var observed = await Record.ExceptionAsync(() => client.GetResponseAsync(Messages, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Same(original, observed);
        recorder.Verify(r => r.Record(It.Is<TokenUsageRecord>(record => record.Status == (cancellation ? UsageExecutionStatus.Cancelled : UsageExecutionStatus.Failed))), Times.Once);
    }
}
