using Microsoft.Extensions.AI;
using Moq;

namespace AgentEvaluationTests.Infrastructure;

public static class MockChatClientFactory
{
    public static Mock<IChatClient> Create(
        string employeeRole,
        InvocationTracker tracker,
        Func<
            IEnumerable<ChatMessage>,
            ChatOptions?,
            CancellationToken,
            Task<ChatResponse>> responseHandler)
    {
        var mock = new Mock<IChatClient>();

        mock.Setup(client => client.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .Returns((
                IEnumerable<ChatMessage> messages,
                ChatOptions? options,
                CancellationToken cancellationToken) =>
            {
                var capturedMessages = messages.ToArray();

                tracker.Record(
                    employeeRole,
                    capturedMessages,
                    cancellationToken);

                cancellationToken.ThrowIfCancellationRequested();

                return responseHandler(
                    capturedMessages,
                    options,
                    cancellationToken);
            });

        return mock;
    }

    public static ChatResponse CreateResponse(string text)
    {
        return new ChatResponse(
            new ChatMessage(
                ChatRole.Assistant,
                text));
    }
}