using System.Runtime.CompilerServices;
using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Moq;
using Organization.Contracts.Usage;
using Organization.Infrastructure.Usage;
using Xunit;

namespace AgentEvaluationTests.Usage;

public sealed class StreamingUsageTrackingTests
{
    private static readonly ChatMessage[] Messages =
    [
        new(ChatRole.User, "Streaming test")
    ];

    private static UsageTrackingChatClient CreateClient(
        InMemoryUsageRecorder recorder,
        IAsyncEnumerable<ChatResponseUpdate> updates,
        ILogger<UsageTrackingChatClient>? logger = null,
        StreamingUsageAggregationMode? mode = null,
        string? requestedProcessingTier = null)
    {
        var mock = new Mock<IChatClient>();

        mock.Setup(x => x.GetStreamingResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .Returns(updates);

        if (mode is { } selectedMode)
        {
            return new UsageTrackingChatClient(
                mock.Object, recorder, new UsageExecutionContext(),
                "CTO", "Mock", "test-model", logger, selectedMode,
                requestedProcessingTier);
        }

        return new UsageTrackingChatClient(
            mock.Object, recorder, new UsageExecutionContext(),
            "CTO", "Mock", "test-model", logger,
            requestedProcessingTier: requestedProcessingTier);
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> MultipleUsageReports()
    {
        foreach (var (input, output) in new[] { (10, 5), (20, 7), (30, 8) })
        {
            yield return new ChatResponseUpdate
            {
                Contents =
                [
                    new UsageContent(new UsageDetails
                    {
                        InputTokenCount = input,
                        OutputTokenCount = output,
                        TotalTokenCount = input + output
                    })
                ]
            };
            await Task.Yield();
        }
    }

    private static async IAsyncEnumerable<ChatResponseUpdate>
        SuccessfulStream()
    {
        yield return new ChatResponseUpdate
        {
            Contents =
            [
                new TextContent("Hello")
            ]
        };

        await Task.Yield();

        yield return new ChatResponseUpdate
        {
            ModelId = "actual-test-model",
            Contents =
            [
                new UsageContent(
                    new UsageDetails
                    {
                        InputTokenCount = 100,
                        OutputTokenCount = 25,
                        TotalTokenCount = 125
                    })
            ]
        };
    }

    private static async IAsyncEnumerable<ChatResponseUpdate>
        FailedStream()
    {
        yield return new ChatResponseUpdate
        {
            Contents =
            [
                new TextContent("Partial response")
            ]
        };

        await Task.Yield();

        throw new InvalidOperationException(
            "Synthetic streaming failure");
    }

    private static async IAsyncEnumerable<ChatResponseUpdate>
        CancelledStream(
            [EnumeratorCancellation]
            CancellationToken cancellationToken = default)
    {
        yield return new ChatResponseUpdate
        {
            Contents =
            [
                new TextContent("Partial response")
            ]
        };

        await Task.Delay(
            Timeout.InfiniteTimeSpan,
            cancellationToken);
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> TierReports(
        params string?[] tiers)
    {
        foreach (var tier in tiers)
        {
            var update = new ChatResponseUpdate();
            if (tier is not null)
            {
                update.AdditionalProperties = new AdditionalPropertiesDictionary
                {
                    [ProviderUsageMetadata.ActualProcessingTier] = tier
                };
            }

            yield return update;
            await Task.Yield();
        }
    }

    [Theory]
    [InlineData("standard", null, "standard", "standard")]
    [InlineData(null, " ", null, null)]
    [InlineData("standard", "priority", "standard", "Unsupported:ConflictingResponseTiers")]
    public async Task RecordsAccumulatedStreamingTier(
        string? first, string? second, string? third, string? expected)
    {
        var recorder = new InMemoryUsageRecorder();
        using var client = CreateClient(
            recorder, TierReports(first, second, third), requestedProcessingTier: "priority");

        await foreach (var update in client.GetStreamingResponseAsync(Messages))
        {
        }

        var record = Assert.Single(recorder.GetRecords());
        Assert.True(record.IsStreaming);
        Assert.Equal(UsageExecutionStatus.Completed, record.Status);
        Assert.Equal("priority", record.RequestedProcessingTier);
        Assert.Equal(expected, record.ActualProcessingTier);
    }

    [Fact]
    public async Task RecordsTierOnAbandonedStream()
    {
        var recorder = new InMemoryUsageRecorder();
        using var client = CreateClient(
            recorder, TierReports("standard", "priority"), requestedProcessingTier: "priority");

        await foreach (var update in client.GetStreamingResponseAsync(Messages))
        {
            break;
        }

        var record = Assert.Single(recorder.GetRecords());
        Assert.Equal(UsageExecutionStatus.Incomplete, record.Status);
        Assert.Equal("priority", record.RequestedProcessingTier);
        Assert.Equal("standard", record.ActualProcessingTier);
    }

    [Fact]
    public async Task USG_009_RecordsCompletedStream()
    {
        var recorder = new InMemoryUsageRecorder();

        using var client =
            CreateClient(recorder, SuccessfulStream());

        var updateCount = 0;

        await foreach (
            var update in client.GetStreamingResponseAsync(
                Messages))
        {
            updateCount++;
        }

        var record = Assert.Single(recorder.GetRecords());

        Assert.Equal(2, updateCount);
        Assert.True(record.IsStreaming);
        Assert.Equal(100L, record.InputTokens);
        Assert.Equal(25L, record.OutputTokens);
        Assert.Equal(125L, record.TotalTokens);

        Assert.Equal(
            UsageExecutionStatus.Completed,
            record.Status);
    }

    [Fact]
    public async Task MultipleReports_DefaultModeWarnsAndLeavesUsageUnknown()
    {
        var recorder = new InMemoryUsageRecorder();
        var logger = new Mock<ILogger<UsageTrackingChatClient>>();
        using var client = CreateClient(recorder, MultipleUsageReports(), logger.Object);

        var updates = 0;
        await foreach (var update in client.GetStreamingResponseAsync(
            Messages, cancellationToken: TestContext.Current.CancellationToken))
        {
            updates++;
        }

        var record = Assert.Single(recorder.GetRecords());
        Assert.Equal(3, updates);
        Assert.Equal(UsageExecutionStatus.Completed, record.Status);
        Assert.Null(record.InputTokens);
        Assert.Null(record.OutputTokens);
        Assert.Null(record.TotalTokens);
        Assert.False(record.HasUsageData);
        logger.Verify(x => x.Log(
            LogLevel.Warning,
            It.IsAny<EventId>(),
            It.Is<It.IsAnyType>((state, _) =>
                state != null && (state.ToString() ?? string.Empty)
                    .Contains("Multiple streaming usage reports")),
            It.IsAny<Exception?>(),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }

    [Theory]
    [InlineData(StreamingUsageAggregationMode.Incremental, 60L, 20L, 80L)]
    [InlineData(StreamingUsageAggregationMode.Cumulative, 30L, 8L, 38L)]
    public async Task MultipleReports_UseSelectedAggregationMode(
        StreamingUsageAggregationMode mode, long input, long output, long total)
    {
        var recorder = new InMemoryUsageRecorder();
        var logger = new Mock<ILogger<UsageTrackingChatClient>>();
        using var client = CreateClient(recorder, MultipleUsageReports(), logger.Object, mode);

        await foreach (var update in client.GetStreamingResponseAsync(
            Messages, cancellationToken: TestContext.Current.CancellationToken))
        {
        }

        var record = Assert.Single(recorder.GetRecords());
        Assert.Equal(UsageExecutionStatus.Completed, record.Status);
        Assert.Equal(input, record.InputTokens);
        Assert.Equal(output, record.OutputTokens);
        Assert.Equal(total, record.TotalTokens);
        logger.Verify(x => x.Log(
            LogLevel.Warning,
            It.IsAny<EventId>(),
            It.IsAny<It.IsAnyType>(),
            It.IsAny<Exception?>(),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Never);
    }

    [Fact]
    public async Task USG_010_RecordsAbandonedStream()
    {
        var recorder = new InMemoryUsageRecorder();

        using var client =
            CreateClient(recorder, SuccessfulStream());

        await foreach (
            var update in client.GetStreamingResponseAsync(
                Messages))
        {
            break;
        }

        var record = Assert.Single(recorder.GetRecords());

        Assert.True(record.IsStreaming);

        Assert.Equal(
            UsageExecutionStatus.Incomplete,
            record.Status);

        Assert.False(record.HasUsageData);
    }

    [Fact]
    public async Task USG_011_RecordsStreamingFailure()
    {
        var recorder = new InMemoryUsageRecorder();

        using var client =
            CreateClient(recorder, FailedStream());

        await Assert.ThrowsAsync<InvalidOperationException>(
            async () =>
            {
                await foreach (
                    var update in client
                        .GetStreamingResponseAsync(Messages))
                {
                }
            });

        var record = Assert.Single(recorder.GetRecords());

        Assert.Equal(
            UsageExecutionStatus.Failed,
            record.Status);

        Assert.True(record.IsStreaming);
    }

    [Fact]
    public async Task USG_012_RecordsStreamingCancellation()
    {
        var recorder = new InMemoryUsageRecorder();

        using var cancellation =
            new CancellationTokenSource();

        using var client =
            CreateClient(
                recorder,
                CancelledStream(cancellation.Token));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () =>
            {
                await foreach (
                    var update in client
                        .GetStreamingResponseAsync(
                            Messages,
                            cancellationToken:
                                cancellation.Token))
                {
                    cancellation.Cancel();
                }
            });

        var record = Assert.Single(recorder.GetRecords());

        Assert.Equal(
            UsageExecutionStatus.Cancelled,
            record.Status);

        Assert.True(record.IsStreaming);
    }
}