using Organization.Application.Services.Financial;
using AI.OpenAI.Middleware;
using Microsoft.Extensions.AI;
using Moq;
using OpenAI.Chat;
using Xunit;

using MEAIChatMessage = Microsoft.Extensions.AI.ChatMessage;

namespace AgentEvaluationTests.Financial;

public sealed class OutputTokenEnforcementTests
{
    private const string Model = "gpt-6-luna";

    private static OpenAIProcessingTierChatClient CreateClient(
        IChatClient innerClient)
    {
        return new OpenAIProcessingTierChatClient(
            innerClient,
            Model,
            new OutputTokenLimitPolicy(2048));
    }

    private static MEAIChatMessage[] CreateMessages()
    {
        return
        [
            new MEAIChatMessage(
                ChatRole.User,
                "Synthetic output limit test.")
        ];
    }

    [Theory]
    [InlineData(null, 2048)]
    [InlineData(512, 512)]
    [InlineData(2048, 2048)]
    public async Task BND2B_010_EnforcesNonStreamingOutputLimit(
        int? requested,
        int expected)
    {
        var inner = new Mock<IChatClient>();

        ChatOptions? captured = null;

        inner.Setup(client => client.GetResponseAsync(
                It.IsAny<IEnumerable<MEAIChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .Callback<
                IEnumerable<MEAIChatMessage>,
                ChatOptions?,
                CancellationToken>(
                (_, options, _) => captured = options)
            .ReturnsAsync(
                new ChatResponse(
                    new MEAIChatMessage(
                        ChatRole.Assistant,
                        "Synthetic response.")));

        using var client = CreateClient(inner.Object);

        var callerOptions = new ChatOptions
        {
            MaxOutputTokens = requested
        };

        await client.GetResponseAsync(
            CreateMessages(),
            callerOptions,
            TestContext.Current.CancellationToken);

        Assert.NotNull(captured);

        Assert.Equal(
            expected,
            captured.MaxOutputTokens);

        Assert.NotNull(captured.RawRepresentationFactory);

        var nativeOptions =
            Assert.IsType<ChatCompletionOptions>(
                captured.RawRepresentationFactory(inner.Object));

        Assert.Equal(
            expected,
            nativeOptions.MaxOutputTokenCount);

        Assert.Equal(
            requested,
            callerOptions.MaxOutputTokens);

        inner.Verify(client => client.GetResponseAsync(
                It.IsAny<IEnumerable<MEAIChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Theory]
    [InlineData(2049)]
    [InlineData(4096)]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task BND2B_011_RejectsInvalidNonStreamingLimit(
        int requested)
    {
        var inner = new Mock<IChatClient>(
            MockBehavior.Strict);
        inner.Setup(client => client.Dispose());

        using var client = CreateClient(inner.Object);

        var options = new ChatOptions
        {
            MaxOutputTokens = requested
        };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            async () =>
            {
                await client.GetResponseAsync(
                    CreateMessages(),
                    options,
                    TestContext.Current.CancellationToken);
            });

        inner.Verify(client => client.GetResponseAsync(
                It.IsAny<IEnumerable<MEAIChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task BND2B_012_RejectsCallerNativeFactory()
    {
        var inner = new Mock<IChatClient>(
            MockBehavior.Strict);
        inner.Setup(client => client.Dispose());

        using var client = CreateClient(inner.Object);

        var options = new ChatOptions
        {
            MaxOutputTokens = 512,

            RawRepresentationFactory = _ =>
                new ChatCompletionOptions
                {
                    MaxOutputTokenCount = 100_000
                }
        };

        var exception = await Record.ExceptionAsync(
            async () =>
            {
                await client.GetResponseAsync(
                    CreateMessages(),
                    options,
                    TestContext.Current.CancellationToken);
            });

        Assert.NotNull(exception);

        inner.Verify(client => client.GetResponseAsync(
                It.IsAny<IEnumerable<MEAIChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }
}