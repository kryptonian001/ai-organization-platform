using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using Microsoft.Extensions.AI;
using Moq;
using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Usage;
using Organization.Infrastructure.Usage;

namespace AgentEvaluationTests.Financial.PricingMetadata;

public sealed class BillingMetadataStreamCompletionTests
{
    private static readonly ChatMessage[] Messages = [new(ChatRole.User, "Synthetic completion evidence")];

    [Theory]
    [InlineData("completed")]
    [InlineData("failed")]
    [InlineData("cancelled")]
    public async Task R2_NonStreamingCompletionIsNotApplicable(string scenario)
    {
        var inner = new Mock<IChatClient>(MockBehavior.Strict);
        inner.Setup(x => x.Dispose());
        var setup = inner.Setup(x => x.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()));
        if (scenario == "completed")
            setup.ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Synthetic"))
            {
                Usage = new UsageDetails { InputTokenCount = 10, OutputTokenCount = 5, TotalTokenCount = 15 }
            });
        else if (scenario == "cancelled")
            setup.ThrowsAsync(new OperationCanceledException("Synthetic cancellation"));
        else
            setup.ThrowsAsync(new InvalidOperationException("Synthetic failure"));

        var recorder = new InMemoryUsageRecorder();
        using var client = new UsageTrackingChatClient(inner.Object, recorder, new UsageExecutionContext(), "CTO", "OpenAI", "model");
        var error = await Record.ExceptionAsync(() => client.GetResponseAsync(Messages, cancellationToken: TestContext.Current.CancellationToken));
        if (scenario == "completed") Assert.Null(error);
        else if (scenario == "cancelled") Assert.IsAssignableFrom<OperationCanceledException>(error);
        else Assert.IsType<InvalidOperationException>(error);
        var record = Assert.Single(recorder.GetRecords());
        Assert.Equal(scenario switch { "completed" => UsageExecutionStatus.Completed, "cancelled" => UsageExecutionStatus.Cancelled, _ => UsageExecutionStatus.Failed }, record.Status);
        Assert.False(record.IsStreaming);
        Assert.Null(record.MetadataEvidence?.StreamCompletedSuccessfully);
        Assert.Null(record.MetadataEvidence?.ProviderFinishObserved);
        Assert.Equal(BillingEvidenceStatus.Unavailable, record.MetadataEvidence?.StreamingTerminalStatus);
        Assert.Equal(scenario == "completed" ? BillingEvidenceStatus.Available : BillingEvidenceStatus.Missing, record.MetadataEvidence?.MetadataStatus);
        Assert.Equal(scenario == "completed" ? 10 : null, record.InputTokens);
        Assert.Equal(scenario == "completed" ? 5 : null, record.OutputTokens);
        Assert.Equal(scenario == "completed" ? 15 : null, record.TotalTokens);
        inner.Verify(x => x.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("valid", BillingEvidenceStatus.Available)]
    [InlineData("missing", BillingEvidenceStatus.Missing)]
    [InlineData("ambiguous", BillingEvidenceStatus.Ambiguous)]
    [InlineData("invalid", BillingEvidenceStatus.Invalid)]
    [InlineData("inconsistent", BillingEvidenceStatus.Inconsistent)]
    public async Task R2_CompletedStreamIsIndependentOfUsageValidity(string scenario, BillingEvidenceStatus expected)
    {
        var usage = scenario switch
        {
            "valid" or "ambiguous" => new UsageDetails { InputTokenCount = 10, OutputTokenCount = 5, TotalTokenCount = 15 },
            "invalid" => new UsageDetails { InputTokenCount = -1, OutputTokenCount = 5 },
            "inconsistent" => new UsageDetails { InputTokenCount = 10, OutputTokenCount = 5, TotalTokenCount = 99 },
            _ => null
        };
        async IAsyncEnumerable<ChatResponseUpdate> Updates()
        {
            if (usage is not null)
            {
                yield return new ChatResponseUpdate { Contents = [new UsageContent(usage)] };
                if (scenario == "ambiguous") yield return new ChatResponseUpdate { Contents = [new UsageContent(usage)] };
            }
            await Task.Yield();
        }
        var inner = new Mock<IChatClient>(MockBehavior.Strict);
        inner.Setup(x => x.Dispose());
        inner.Setup(x => x.GetStreamingResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>())).Returns(Updates());
        var recorder = new InMemoryUsageRecorder();
        using var client = new UsageTrackingChatClient(inner.Object, recorder, new UsageExecutionContext(), "CTO", "OpenAI", "model");
        await foreach (var _ in client.GetStreamingResponseAsync(Messages, cancellationToken: TestContext.Current.CancellationToken)) { }
        var record = Assert.Single(recorder.GetRecords());
        Assert.Equal(UsageExecutionStatus.Completed, record.Status);
        Assert.True(record.IsStreaming);
        Assert.True(record.MetadataEvidence?.StreamCompletedSuccessfully);
        Assert.Null(record.MetadataEvidence?.ProviderFinishObserved);
        Assert.Equal(BillingEvidenceStatus.Unavailable, record.MetadataEvidence?.StreamingTerminalStatus);
        Assert.Equal(expected, record.MetadataEvidence?.MetadataStatus);
        Assert.Equal(scenario switch { "valid" or "inconsistent" => 10, "invalid" => -1, _ => (long?)null }, record.InputTokens);
        Assert.Equal(scenario switch { "valid" or "invalid" or "inconsistent" => 5, _ => (long?)null }, record.OutputTokens);
        Assert.Equal(scenario switch { "valid" => 15, "inconsistent" => 99, _ => (long?)null }, record.TotalTokens);
        inner.Verify(x => x.GetStreamingResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task R2_DisposalFailureAfterEnumerationRecordsFailure()
    {
        var failure = new InvalidOperationException("Synthetic disposal failure");
        var enumerator = new Mock<IAsyncEnumerator<ChatResponseUpdate>>(MockBehavior.Strict);
        enumerator.Setup(x => x.MoveNextAsync()).Returns(new ValueTask<bool>(false));
        enumerator.Setup(x => x.DisposeAsync()).Returns(new ValueTask(Task.FromException(failure)));
        var stream = new Mock<IAsyncEnumerable<ChatResponseUpdate>>(MockBehavior.Strict);
        stream.Setup(x => x.GetAsyncEnumerator(It.IsAny<CancellationToken>())).Returns(enumerator.Object);
        var inner = new Mock<IChatClient>(MockBehavior.Strict);
        inner.Setup(x => x.Dispose());
        inner.Setup(x => x.GetStreamingResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>())).Returns(stream.Object);
        var recorder = new InMemoryUsageRecorder();
        using var client = new UsageTrackingChatClient(inner.Object, recorder, new UsageExecutionContext(), "CTO", "OpenAI", "model");
        var observed = await Record.ExceptionAsync(async () =>
        {
            await foreach (var _ in client.GetStreamingResponseAsync(Messages, cancellationToken: TestContext.Current.CancellationToken)) { }
        });
        Assert.Same(failure, observed);
        var record = Assert.Single(recorder.GetRecords());
        Assert.True(record.IsStreaming);
        Assert.Equal(UsageExecutionStatus.Failed, record.Status);
        Assert.False(record.MetadataEvidence?.StreamCompletedSuccessfully);
        Assert.Equal(BillingEvidenceStatus.Unavailable, record.MetadataEvidence?.StreamingTerminalStatus);
        Assert.Equal(BillingEvidenceStatus.Missing, record.MetadataEvidence?.MetadataStatus);
        Assert.False(record.HasUsageData);
        enumerator.Verify(x => x.DisposeAsync(), Times.Once);
        inner.Verify(x => x.GetStreamingResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task R2_RecorderFailurePreservesPrimaryFailureAndEvidence(bool streaming, bool cancellation)
    {
        Exception failure = cancellation ? new OperationCanceledException("Synthetic cancellation") : new InvalidOperationException("Synthetic failure");
        async IAsyncEnumerable<ChatResponseUpdate> Updates()
        {
            await Task.Yield();
            if (failure is not null) throw failure;
            yield break;
        }
        var inner = new Mock<IChatClient>(MockBehavior.Strict);
        inner.Setup(x => x.Dispose());
        if (streaming)
            inner.Setup(x => x.GetStreamingResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>())).Returns(Updates());
        else
            inner.Setup(x => x.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>())).ThrowsAsync(failure);
        TokenUsageRecord? attempted = null;
        var recorder = new Mock<IUsageRecorder>();
        recorder.Setup(x => x.Record(It.IsAny<TokenUsageRecord>())).Callback<TokenUsageRecord>(record => attempted = record).Throws(new InvalidOperationException("Synthetic recorder failure"));
        using var client = new UsageTrackingChatClient(inner.Object, recorder.Object, new UsageExecutionContext(), "CTO", "OpenAI", "model");
        var observed = await Record.ExceptionAsync(async () =>
        {
            if (streaming)
            {
                await foreach (var _ in client.GetStreamingResponseAsync(Messages, cancellationToken: TestContext.Current.CancellationToken)) { }
            }
            else await client.GetResponseAsync(Messages, cancellationToken: TestContext.Current.CancellationToken);
        });
        Assert.Same(failure, observed);
        var record = Assert.IsType<TokenUsageRecord>(attempted);
        Assert.Equal(cancellation ? UsageExecutionStatus.Cancelled : UsageExecutionStatus.Failed, record.Status);
        Assert.Equal(streaming, record.IsStreaming);
        Assert.Equal(streaming ? false : null, record.MetadataEvidence?.StreamCompletedSuccessfully);
        Assert.Equal(BillingEvidenceStatus.Unavailable, record.MetadataEvidence?.StreamingTerminalStatus);
        Assert.Equal(BillingEvidenceStatus.Missing, record.MetadataEvidence?.MetadataStatus);
        Assert.False(record.HasUsageData);
        recorder.Verify(x => x.Record(It.IsAny<TokenUsageRecord>()), Times.Once);
        if (streaming) inner.Verify(x => x.GetStreamingResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()), Times.Once);
        else inner.Verify(x => x.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(), It.IsAny<ChatOptions?>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}
