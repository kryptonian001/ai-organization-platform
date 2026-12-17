using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using AgentEvaluationTests.Infrastructure;
using Microsoft.Extensions.AI;
using Moq;
using Organization.Application.Services.Financial;
using Organization.Application.Services.Security;
using Organization.Contracts.Security;
using Organization.Contracts.Usage;
using Organization.Infrastructure.Usage;

namespace AgentEvaluationTests.Usage;

public sealed class RequestOccurrenceCorrelationTests
{
    private static readonly ChatMessage[] Messages =
    [
        new(ChatRole.User, "Request occurrence test")
    ];

    [Fact]
    public async Task NonStreamingUsageRetainsOccurrenceSeparateFromAuthorizationIssuance()
    {
        var startedAt = new DateTimeOffset(2026, 3, 15, 12, 0, 0, TimeSpan.Zero);
        var issuedAt = startedAt.AddSeconds(3);
        var clock = new RequestStartThenIssuanceTimeProvider(startedAt, issuedAt);
        var recorder = new InMemoryUsageRecorder();
        var authorizationContext = CreateAuthorizationContext(clock);
        ProviderRequestAuthorization? capturedAuthorization = null;
        var inner = new Mock<IChatClient>();
        inner.Setup(x => x.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                capturedAuthorization = authorizationContext.Current;
                return Task.FromResult(new ChatResponse(
                    new ChatMessage(ChatRole.Assistant, "Synthetic response")));
            });

        using var client = CreateClient(inner.Object, recorder, authorizationContext, clock);
        await client.GetResponseAsync(Messages, cancellationToken: TestContext.Current.CancellationToken);

        var record = Assert.Single(recorder.GetRecords());
        Assert.NotNull(capturedAuthorization);
        Assert.Equal(startedAt, capturedAuthorization.RequestOccurredAtUtc);
        Assert.Equal(issuedAt, capturedAuthorization.IssuedAt);
        Assert.NotEqual(capturedAuthorization.RequestOccurredAtUtc, capturedAuthorization.IssuedAt);
        Assert.Equal(startedAt, record.StartedAt);
        Assert.Equal(issuedAt, record.CompletedAt);
    }

    [Fact]
    public async Task StreamingUsageRetainsOriginalOccurrenceAfterInitialAuthorizationScope()
    {
        var startedAt = new DateTimeOffset(2026, 3, 15, 12, 0, 0, TimeSpan.Zero);
        var issuedAt = startedAt.AddSeconds(3);
        var clock = new RequestStartThenIssuanceTimeProvider(startedAt, issuedAt);
        var recorder = new InMemoryUsageRecorder();
        var authorizationContext = CreateAuthorizationContext(clock);
        ProviderRequestAuthorization? capturedAuthorization = null;
        var inner = new Mock<IChatClient>();
        inner.Setup(x => x.GetStreamingResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .Returns(Updates(authorizationContext, authorization =>
                capturedAuthorization = authorization));

        using var client = CreateClient(inner.Object, recorder, authorizationContext, clock);
        await foreach (var _ in client.GetStreamingResponseAsync(
            Messages,
            cancellationToken: TestContext.Current.CancellationToken))
        {
        }

        var record = Assert.Single(recorder.GetRecords());
        Assert.NotNull(capturedAuthorization);
        Assert.Equal(startedAt, capturedAuthorization.RequestOccurredAtUtc);
        Assert.Equal(issuedAt, capturedAuthorization.IssuedAt);
        Assert.NotEqual(capturedAuthorization.RequestOccurredAtUtc, capturedAuthorization.IssuedAt);
        Assert.Equal(startedAt, record.StartedAt);
        Assert.Equal(issuedAt, record.CompletedAt);
    }

    private static UsageTrackingChatClient CreateClient(
        IChatClient inner,
        InMemoryUsageRecorder recorder,
        ProviderRequestAuthorizationContext authorizationContext,
        TimeProvider clock)
    {
        var requestPolicy = SyntheticRequestPolicy.Create();
        return new UsageTrackingChatClient(
            inner,
            recorder,
            new UsageExecutionContext(),
            "CTO",
            "OpenAI",
            "gpt-6-luna",
            requestedProcessingTier: "Standard",
            authorizationContext: authorizationContext,
            outputTokenLimitPolicy: new OutputTokenLimitPolicy(2048),
            timeProvider: clock,
            requestPolicy: requestPolicy,
            policyEvaluator: new ProviderRequestPolicyEvaluator(requestPolicy, clock));
    }

    private static ProviderRequestAuthorizationContext CreateAuthorizationContext(TimeProvider clock) =>
        new(clock, SyntheticRequestPolicy.CreateEvaluator(clock));

    private static async IAsyncEnumerable<ChatResponseUpdate> Updates(
        ProviderRequestAuthorizationContext authorizationContext,
        Action<ProviderRequestAuthorization?> capture)
    {
        capture(authorizationContext.Current);
        yield return new ChatResponseUpdate
        {
            Contents = [new TextContent("Synthetic stream")]
        };
        await Task.Yield();
    }

    private sealed class RequestStartThenIssuanceTimeProvider(
        DateTimeOffset startedAt,
        DateTimeOffset issuedAt) : TimeProvider
    {
        private int _calls;

        public override DateTimeOffset GetUtcNow() =>
            Interlocked.Increment(ref _calls) == 1 ? startedAt : issuedAt;
    }
}
