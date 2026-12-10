using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using Microsoft.Extensions.AI;
using Moq;
using Organization.Application.Exceptions;
using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Usage;
using Xunit;

namespace AgentEvaluationTests.Usage;

public sealed class UsageExceptionTests
{
    private static Mock<IUsageRecorder>
        CreateFailingRecorder()
    {
        var recorder = new Mock<IUsageRecorder>();

        recorder.Setup(x => x.Record(
                It.IsAny<TokenUsageRecord>()))
            .Throws(
                new InvalidOperationException(
                    "Synthetic recorder failure"));

        return recorder;
    }

    private static UsageTrackingChatClient CreateClient(
        Mock<IChatClient> client,
        Mock<IUsageRecorder> recorder)
    {
        return new UsageTrackingChatClient(
            client.Object,
            recorder.Object,
            new UsageExecutionContext(),
            "CTO",
            "Mock",
            "test-model");
    }

    [Fact]
    public async Task USGH_009_PreservesProviderException()
    {
        var providerException =
            new TimeoutException(
                "Synthetic provider failure");

        var mock = new Mock<IChatClient>();

        mock.Setup(x => x.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(providerException);

        var recorder = CreateFailingRecorder();

        using var client =
            CreateClient(mock, recorder);

        var exception =
            await Assert.ThrowsAsync<TimeoutException>(
                () => client.GetResponseAsync(
                    [new ChatMessage(ChatRole.User, "Test")],
                    cancellationToken:
                        TestContext.Current.CancellationToken));

        Assert.Same(providerException, exception);

        recorder.Verify(
            x => x.Record(It.IsAny<TokenUsageRecord>()),
            Times.Once);
    }

    [Fact]
    public async Task USGH_010_ReportsAccountingFailure()
    {
        var mock = new Mock<IChatClient>();

        mock.Setup(x => x.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
                new ChatResponse(
                    new ChatMessage(
                        ChatRole.Assistant,
                        "Success")));

        var recorder = CreateFailingRecorder();

        using var client =
            CreateClient(mock, recorder);

        await Assert.ThrowsAsync<UsageRecordingException>(
            () => client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "Test")],
                cancellationToken:
                    TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task USGH_011_PreservesCancellation()
    {
        using var cancellation =
            CancellationTokenSource.CreateLinkedTokenSource(
                TestContext.Current.CancellationToken);

        cancellation.Cancel();

        var mock = new Mock<IChatClient>();

        mock.Setup(x => x.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.FromCanceled<ChatResponse>(
                cancellation.Token));

        var recorder = CreateFailingRecorder();

        using var client =
            CreateClient(mock, recorder);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "Test")],
                cancellationToken: cancellation.Token));
    }

    [Fact]
    public async Task USGH_012_PreservesStreamException()
    {
        var primaryException =
            new TimeoutException("Stream failure");

        var enumerator =
            new Mock<IAsyncEnumerator<ChatResponseUpdate>>();

        enumerator.Setup(x => x.MoveNextAsync())
            .Returns(new ValueTask<bool>(
                Task.FromException<bool>(
                    primaryException)));

        enumerator.Setup(x => x.DisposeAsync())
            .Returns(new ValueTask(
                Task.FromException(
                    new InvalidOperationException(
                        "Disposal failure"))));

        var stream =
            new Mock<IAsyncEnumerable<ChatResponseUpdate>>();

        stream.Setup(x => x.GetAsyncEnumerator(
                It.IsAny<CancellationToken>()))
            .Returns(enumerator.Object);

        var mock = new Mock<IChatClient>();

        mock.Setup(x => x.GetStreamingResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .Returns(stream.Object);

        var recorder = CreateFailingRecorder();

        using var client =
            CreateClient(mock, recorder);

        var exception =
            await Assert.ThrowsAsync<TimeoutException>(
                async () =>
                {
                    await foreach (
                        var update in client
                            .GetStreamingResponseAsync(
                                [
                                    new ChatMessage(
                                        ChatRole.User,
                                        "Test")
                                ],
                                cancellationToken:
                                    TestContext.Current
                                        .CancellationToken))
                    {
                    }
                });

        Assert.Same(primaryException, exception);

        enumerator.Verify(
            x => x.DisposeAsync(),
            Times.Once);
    }
}