using Agents.Runtime.Context;
using Organization.Contracts.Security;
using Xunit;
using AgentEvaluationTests.Infrastructure;

namespace AgentEvaluationTests.Security;

public sealed class ProviderRequestAuthorizationTests
{
    private static ProviderRequestAuthorization CreateAuthorization(
        TimeProvider clock)
    {
        var now = clock.GetUtcNow();

        return new ProviderRequestAuthorization(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "SRE",
            "OpenAI",
            "gpt-6-luna",
            "Standard",
            2048,
            false,
            now,
            now.AddMinutes(2));
    }

    [Fact]
    public void GATE_001_NoAuthorizationByDefault()
    {
        var context =
            new ProviderRequestAuthorizationContext(
                TimeProvider.System,
                SyntheticRequestPolicy.CreateEvaluator(
                    TimeProvider.System));

        Assert.Null(context.Current);
        Assert.False(context.TryConsume(Guid.NewGuid()));
    }

    [Fact]
    public void GATE_002_DisposedAuthorizationCannotBeConsumed()
    {
        var context =
            new ProviderRequestAuthorizationContext(
                TimeProvider.System,
                SyntheticRequestPolicy.CreateEvaluator(
                    TimeProvider.System));

        var authorization =
            CreateAuthorization(TimeProvider.System);

        using (context.BeginScope(authorization))
        {
            Assert.Equal(authorization, context.Current);
        }

        Assert.Null(context.Current);
        Assert.False(
            context.TryConsume(authorization.RequestId));
    }

    [Fact]
    public void GATE_003_AuthorizationCanOnlyBeConsumedOnce()
    {
        var context =
            new ProviderRequestAuthorizationContext(
                TimeProvider.System,
                SyntheticRequestPolicy.CreateEvaluator(
                    TimeProvider.System));

        var authorization =
            CreateAuthorization(TimeProvider.System);

        using var scope =
            context.BeginScope(authorization);

        Assert.True(
            context.TryConsume(authorization.RequestId));

        Assert.False(
            context.TryConsume(authorization.RequestId));

        Assert.Null(context.Current);
    }

    [Fact]
    public async Task GATE_004_ConcurrentConsumptionIsAtomic()
    {
        var context =
            new ProviderRequestAuthorizationContext(
                TimeProvider.System,
                SyntheticRequestPolicy.CreateEvaluator(
                    TimeProvider.System));

        var authorization =
            CreateAuthorization(TimeProvider.System);

        using var scope =
            context.BeginScope(authorization);

        var results = await Task.WhenAll(
            Enumerable.Range(0, 32)
                .Select(_ => Task.Run(
                    () => context.TryConsume(
                        authorization.RequestId),
                    TestContext.Current.CancellationToken)));

        Assert.Equal(1, results.Count(result => result));
    }

    [Fact]
    public void GATE_005_ExpiredAuthorizationCannotBeConsumed()
    {
        var clock = new AdjustableTimeProvider();

        var context =
            new ProviderRequestAuthorizationContext(clock, SyntheticRequestPolicy.CreateEvaluator(clock));

        var authorization = CreateAuthorization(clock);

        using var scope =
            context.BeginScope(authorization);

        clock.Advance(TimeSpan.FromMinutes(3));

        Assert.Null(context.Current);
        Assert.False(
            context.TryConsume(authorization.RequestId));
    }

    [Fact]
    public void GATE_006_IncorrectRequestIdCannotConsumeAuthorization()
    {
        var context =
            new ProviderRequestAuthorizationContext(
                TimeProvider.System,
                SyntheticRequestPolicy.CreateEvaluator(
                    TimeProvider.System));

        var authorization =
            CreateAuthorization(TimeProvider.System);

        using var scope =
            context.BeginScope(authorization);

        Assert.False(context.TryConsume(Guid.NewGuid()));

        Assert.True(
            context.TryConsume(authorization.RequestId));
    }

    [Fact]
    public async Task GATE_007_ConcurrentExecutionsAreIsolated()
    {
        var context =
            new ProviderRequestAuthorizationContext(
                TimeProvider.System,
                SyntheticRequestPolicy.CreateEvaluator(
                    TimeProvider.System));

        var results = await Task.WhenAll(
            Enumerable.Range(0, 16).Select(async _ =>
            {
                var authorization =
                    CreateAuthorization(TimeProvider.System);

                using var scope =
                    context.BeginScope(authorization);

                await Task.Yield();

                Assert.Equal(
                    authorization,
                    context.Current);

                return context.TryConsume(
                    authorization.RequestId);
            }));

        Assert.All(results, result => Assert.True(result));
        Assert.Null(context.Current);
    }

    [Fact]
    public async Task GATE_008_DisposalRevokesInheritedAuthorization()
    {
        var context =
            new ProviderRequestAuthorizationContext(
                TimeProvider.System,
                SyntheticRequestPolicy.CreateEvaluator(
                    TimeProvider.System));

        var authorization =
            CreateAuthorization(TimeProvider.System);

        var signal = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var scope = context.BeginScope(authorization);

        var child = Task.Run(async () =>
        {
            await signal.Task.WaitAsync(
                TestContext.Current.CancellationToken);

            return context.TryConsume(
                authorization.RequestId);
        }, TestContext.Current.CancellationToken);

        scope.Dispose();

        signal.SetResult();

        Assert.False(await child);
    }

    private sealed class AdjustableTimeProvider : TimeProvider
    {
        private DateTimeOffset _now =
            new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan duration)
        {
            _now = _now.Add(duration);
        }
    }
}