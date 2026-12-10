using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using Microsoft.Extensions.AI;
using Moq;
using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Usage;
using Organization.Infrastructure.Usage;
using Xunit;

namespace AgentEvaluationTests.Usage;

public sealed class UsageTrackingTests
{
    private static readonly ChatMessage[] Messages =
    [
        new(ChatRole.User, "Test request")
    ];

    private static UsageTrackingChatClient CreateClient(
        Mock<IChatClient> mock,
        InMemoryUsageRecorder recorder,
        UsageExecutionContext context)
    {
        return new UsageTrackingChatClient(
            mock.Object,
            recorder,
            context,
            "CTO",
            "Mock",
            "test-model");
    }

    private static ChatResponse CreateResponse(
        UsageDetails? usage)
    {
        return new ChatResponse(
            new ChatMessage(ChatRole.Assistant, "Success"))
        {
            ModelId = "actual-test-model",
            Usage = usage
        };
    }

    [Theory]
    [InlineData("standard", "standard")]
    [InlineData(" ", null)]
    [InlineData(null, null)]
    public async Task RecordsNonStreamingProcessingTiers(string? actualTier, string? expectedTier)
    {
        var recorder = new InMemoryUsageRecorder();
        var mock = new Mock<IChatClient>();
        var response = CreateResponse(null);
        if (actualTier is not null)
        {
            response.AdditionalProperties = new AdditionalPropertiesDictionary
            {
                [ProviderUsageMetadata.ActualProcessingTier] = actualTier
            };
        }

        mock.Setup(x => x.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(response);

        using var client = new UsageTrackingChatClient(
            mock.Object, recorder, new UsageExecutionContext(),
            "CTO", "Mock", "test-model", requestedProcessingTier: "priority");

        await client.GetResponseAsync(Messages);

        var record = Assert.Single(recorder.GetRecords());
        Assert.False(record.IsStreaming);
        Assert.Equal("priority", record.RequestedProcessingTier);
        Assert.Equal(expectedTier, record.ActualProcessingTier);
    }

    [Fact]
    public async Task USG_001_RecordsReportedTokenCounts()
    {
        var recorder = new InMemoryUsageRecorder();
        var context = new UsageExecutionContext();
        var mock = new Mock<IChatClient>();

        var response = CreateResponse(
            new UsageDetails
            {
                InputTokenCount = 100,
                OutputTokenCount = 50,
                TotalTokenCount = 150,
                CachedInputTokenCount = 20
            });

        mock.Setup(x => x.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(response);

        using var client =
            CreateClient(mock, recorder, context);

        var result = await client.GetResponseAsync(Messages);

        var record = Assert.Single(recorder.GetRecords());

        Assert.Same(response, result);
        Assert.Equal(100L, record.InputTokens);
        Assert.Equal(50L, record.OutputTokens);
        Assert.Equal(150L, record.TotalTokens);
        Assert.Equal(20L, record.CachedInputTokens);
        Assert.Equal("CTO", record.AgentName);
        Assert.Equal("Mock", record.Provider);
        Assert.Equal("test-model", record.RequestedModel);
        Assert.Equal(
            "actual-test-model",
            record.ActualModel);

        Assert.Equal(
            UsageExecutionStatus.Completed,
            record.Status);

        Assert.True(record.HasUsageData);
        Assert.True(record.HasCompleteTokenCounts);
        Assert.False(record.IsStreaming);
    }

    [Fact]
    public async Task USG_002_MissingUsageRemainsUnknown()
    {
        var recorder = new InMemoryUsageRecorder();
        var context = new UsageExecutionContext();
        var mock = new Mock<IChatClient>();

        mock.Setup(x => x.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateResponse(null));

        using var client =
            CreateClient(mock, recorder, context);

        await client.GetResponseAsync(Messages);

        var record = Assert.Single(recorder.GetRecords());

        Assert.Null(record.InputTokens);
        Assert.Null(record.OutputTokens);
        Assert.Null(record.TotalTokens);
        Assert.Null(record.CachedInputTokens);
        Assert.False(record.HasUsageData);
        Assert.False(record.HasCompleteTokenCounts);

        Assert.Equal(
            UsageExecutionStatus.Completed,
            record.Status);
    }

    [Fact]
    public async Task USG_003_ZeroTokensRemainKnown()
    {
        var recorder = new InMemoryUsageRecorder();
        var context = new UsageExecutionContext();
        var mock = new Mock<IChatClient>();

        mock.Setup(x => x.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateResponse(
                new UsageDetails
                {
                    InputTokenCount = 0,
                    OutputTokenCount = 0,
                    TotalTokenCount = 0
                }));

        using var client =
            CreateClient(mock, recorder, context);

        await client.GetResponseAsync(Messages);

        var record = Assert.Single(recorder.GetRecords());

        Assert.Equal(0L, record.TotalTokens);
        Assert.True(record.HasUsageData);
        Assert.True(record.HasCompleteTokenCounts);
    }

    [Fact]
    public async Task USG_004_RecordsFailure()
    {
        var recorder = new InMemoryUsageRecorder();
        var context = new UsageExecutionContext();
        var mock = new Mock<IChatClient>();

        mock.Setup(x => x.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(
                new InvalidOperationException(
                    "Synthetic provider failure"));

        using var client =
            CreateClient(mock, recorder, context);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.GetResponseAsync(Messages));

        var record = Assert.Single(recorder.GetRecords());

        Assert.Equal(
            UsageExecutionStatus.Failed,
            record.Status);

        Assert.Equal(
            nameof(InvalidOperationException),
            record.ErrorType);

        Assert.False(record.HasUsageData);
    }

    [Fact]
    public async Task USG_005_RecordsCancellation()
    {
        var recorder = new InMemoryUsageRecorder();
        var context = new UsageExecutionContext();
        var mock = new Mock<IChatClient>();

        using var cancellation = new CancellationTokenSource();

        cancellation.Cancel();

        mock.Setup(x => x.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.FromCanceled<ChatResponse>(
                cancellation.Token));

        using var client =
            CreateClient(mock, recorder, context);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.GetResponseAsync(
                Messages,
                cancellationToken: cancellation.Token));

        var record = Assert.Single(recorder.GetRecords());

        Assert.Equal(
            UsageExecutionStatus.Cancelled,
            record.Status);
    }

    [Fact]
    public async Task USG_006_RecordsExecutionCorrelation()
    {
        var recorder = new InMemoryUsageRecorder();
        var context = new UsageExecutionContext();
        var mock = new Mock<IChatClient>();

        var executionId = Guid.NewGuid();
        var assignmentId = Guid.NewGuid();

        mock.Setup(x => x.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateResponse(null));

        using var client =
            CreateClient(mock, recorder, context);

        using (context.BeginScope(
            executionId,
            assignmentId))
        {
            await client.GetResponseAsync(Messages);
        }

        var record = Assert.Single(recorder.GetRecords());

        Assert.Equal(executionId, record.ExecutionId);
        Assert.Equal(assignmentId, record.AssignmentId);
        Assert.Null(context.Current);
    }

    [Fact]
    public async Task USG_007_RecordsRequestedModelOverride()
    {
        var recorder = new InMemoryUsageRecorder();
        var context = new UsageExecutionContext();
        var mock = new Mock<IChatClient>();

        mock.Setup(x => x.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateResponse(null));

        using var client =
            CreateClient(mock, recorder, context);

        await client.GetResponseAsync(
            Messages,
            new ChatOptions
            {
                ModelId = "override-model"
            });

        var record = Assert.Single(recorder.GetRecords());

        Assert.Equal(
            "override-model",
            record.RequestedModel);
    }

    [Fact]
    public async Task USG_008_RecordsEveryInvocationOnce()
    {
        var recorder = new InMemoryUsageRecorder();
        var context = new UsageExecutionContext();
        var mock = new Mock<IChatClient>();

        mock.Setup(x => x.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateResponse(null));

        using var client =
            CreateClient(mock, recorder, context);

        await client.GetResponseAsync(Messages);
        await client.GetResponseAsync(Messages);

        var records = recorder.GetRecords();

        Assert.Equal(2, records.Count);

        Assert.NotEqual(
            records[0].RequestId,
            records[1].RequestId);

        mock.Verify(x => x.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()),
            Times.Exactly(2));
    }
}