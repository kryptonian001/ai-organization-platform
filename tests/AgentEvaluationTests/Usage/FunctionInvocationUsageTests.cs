using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Moq;
using Organization.Infrastructure.Usage;
using Xunit;

namespace AgentEvaluationTests.Usage;

public sealed class FunctionInvocationUsageTests
{
    [Fact]
    public async Task USGH_008_RecordsEveryToolLoopModelCall()
    {
        var recorder = new InMemoryUsageRecorder();
        var context = new UsageExecutionContext();

        var modelCalls = 0;
        var toolCalls = 0;

        var tool = AIFunctionFactory.Create(
            () =>
            {
                Interlocked.Increment(ref toolCalls);

                return "Synthetic organization data";
            },
            "get_organization_data");

        var mock = new Mock<IChatClient>();

        mock.Setup(x => x.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .Returns((
                IEnumerable<ChatMessage> messages,
                ChatOptions? options,
                CancellationToken cancellationToken) =>
            {
                cancellationToken
                    .ThrowIfCancellationRequested();

                var call = Interlocked.Increment(
                    ref modelCalls);

                if (call == 1)
                {
                    var toolRequest = new ChatMessage(
                        ChatRole.Assistant,
                        [
                            new FunctionCallContent(
                                "call-001",
                                tool.Name,
                                new Dictionary<string, object?>())
                        ]);

                    return Task.FromResult(
                        new ChatResponse(toolRequest)
                        {
                            Usage = new UsageDetails
                            {
                                InputTokenCount = 100,
                                OutputTokenCount = 20,
                                TotalTokenCount = 120
                            }
                        });
                }

                if (call == 2)
                {
                    Assert.Contains(
                        messages.SelectMany(x => x.Contents),
                        content =>
                            content is FunctionResultContent);

                    return Task.FromResult(
                        new ChatResponse(
                            new ChatMessage(
                                ChatRole.Assistant,
                                "Final response"))
                        {
                            Usage = new UsageDetails
                            {
                                InputTokenCount = 150,
                                OutputTokenCount = 50,
                                TotalTokenCount = 200
                            }
                        });
                }

                throw new InvalidOperationException(
                    "Unexpected additional model request.");
            });

        using var trackedClient =
            new UsageTrackingChatClient(
                mock.Object,
                recorder,
                context,
                "CTO",
                "Mock",
                "test-model");

        var agent = new ChatClientAgent(
            trackedClient,
            new ChatClientAgentOptions
            {
                Name = "CTO",
                ChatOptions = new ChatOptions
                {
                    Instructions =
                        "Use the available organization tool.",
                    Tools = [tool]
                }
            });

        var executionId = Guid.NewGuid();

        using (context.BeginScope(executionId))
        {
            await agent.RunAsync(
                "Retrieve organization information.",
                cancellationToken:
                    TestContext.Current.CancellationToken);
        }

        var records = recorder.GetRecords(executionId);

        Assert.Equal(2, modelCalls);
        Assert.Equal(1, toolCalls);
        Assert.Equal(2, records.Count);

        Assert.Equal(
            320L,
            records.Sum(x => x.TotalTokens!.Value));

        Assert.Equal(
            2,
            records.Select(x => x.RequestId)
                .Distinct()
                .Count());
    }
}