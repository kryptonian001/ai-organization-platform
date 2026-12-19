using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Organization.Contracts.Security;
using Xunit;

namespace AgentEvaluationTests.Security;

public sealed class ProviderRequestAuthorizationRemediationTests
{
    [Fact]
    public void GATE_R1_023_NestedScopesRestoreOuterAuthorization()
    {
        var context = new ProviderRequestAuthorizationContext(TimeProvider.System, SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System));
        var outer = Authorization(Guid.NewGuid());
        var inner = Authorization(Guid.NewGuid());
        using var outerScope = context.BeginScope(outer);

        Assert.Equal(outer, context.Current);
        using (context.BeginScope(inner))
        {
            Assert.Equal(inner, context.Current);
            var innerOwner = Owner(inner.RequestId);
            Assert.True(context.TryBindReservation(inner.RequestId, innerOwner));
            Assert.True(context.TryConsume(inner.RequestId, innerOwner, out _));
            Assert.Null(context.Current);
        }

        Assert.Equal(outer, context.Current);
        var outerOwner = Owner(outer.RequestId);
        Assert.True(context.TryBindReservation(outer.RequestId, outerOwner));
        Assert.True(context.TryConsume(outer.RequestId, outerOwner, out _));
        Assert.Null(context.Current);
    }

    [Fact]
    public void R1_MetadataRemainsBoundToEachNestedAuthorizationInstance()
    {
        var context = new ProviderRequestAuthorizationContext(TimeProvider.System, SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System));
        var outer = Authorization(Guid.NewGuid());
        var inner = Authorization(Guid.NewGuid());
        using (context.BeginScope(outer))
        {
            context.SetProviderResponseMetadata(outer.RequestId, "req_outer", "completion_outer");
            using (context.BeginScope(inner))
            {
                context.SetProviderResponseMetadata(outer.RequestId, "wrong", "wrong");
                Assert.False(context.TryGetProviderResponseMetadata(outer.RequestId, out _, out _));
                context.SetProviderResponseMetadata(inner.RequestId, "req_inner", "completion_inner");
                Assert.True(context.TryGetProviderResponseMetadata(inner.RequestId, out var innerRequest, out var innerCompletion));
                Assert.Equal("req_inner", innerRequest);
                Assert.Equal("completion_inner", innerCompletion);
            }
            Assert.False(context.TryGetProviderResponseMetadata(inner.RequestId, out _, out _));
            Assert.True(context.TryGetProviderResponseMetadata(outer.RequestId, out var request, out var completion));
            Assert.Equal("req_outer", request);
            Assert.Equal("completion_outer", completion);
        }
        Assert.False(context.TryGetProviderResponseMetadata(outer.RequestId, out _, out _));
        using (context.BeginScope(Authorization(outer.RequestId)))
            Assert.False(context.TryGetProviderResponseMetadata(outer.RequestId, out _, out _));
    }

    [Fact]
    public void GATE_R1_024_OutOfOrderDisposalCannotReactivateRevokedAuthorization()
    {
        var context = new ProviderRequestAuthorizationContext(TimeProvider.System, SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System));
        var outer = Authorization(Guid.NewGuid());
        var inner = Authorization(Guid.NewGuid());
        var outerScope = context.BeginScope(outer);
        var innerScope = context.BeginScope(inner);

        outerScope.Dispose();
        Assert.Equal(inner, context.Current);
        innerScope.Dispose();

        Assert.Null(context.Current);
        Assert.False(context.TryConsume(outer.RequestId));
        Assert.False(context.TryConsume(inner.RequestId));
    }

    [Fact]
    public async Task GATE_R1_025_InheritedChildCannotConsumeConsumedAuthorization()
    {
        var context = new ProviderRequestAuthorizationContext(TimeProvider.System, SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System));
        var authorization = Authorization(Guid.NewGuid());
        using var scope = context.BeginScope(authorization);
        var owner = Owner(authorization.RequestId);
        Assert.True(context.TryBindReservation(authorization.RequestId, owner));
        Assert.True(context.TryConsume(authorization.RequestId, owner, out _));

        var child = Task.Run(
            () => context.TryConsume(authorization.RequestId, owner, out _),
            TestContext.Current.CancellationToken);

        Assert.False(await child);
        Assert.Null(context.Current);
    }

    [Fact]
    public void GATE_R1_026_SameIdCanBeAuthorizedAgainInANewTrustedScope()
    {
        var context = new ProviderRequestAuthorizationContext(TimeProvider.System, SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System));
        var requestId = Guid.NewGuid();
        var first = Authorization(requestId);

        using (context.BeginScope(first))
        {
            var owner = Owner(requestId);
            Assert.True(context.TryBindReservation(requestId, owner));
            Assert.True(context.TryConsume(requestId, owner, out _));
        }

        var issuedAt = DateTimeOffset.UtcNow;
        var recreated = first with
        {
            ExecutionId = Guid.NewGuid(),
            AssignmentId = Guid.NewGuid(),
            IssuedAt = issuedAt,
            ExpiresAt = issuedAt.AddMinutes(2),
            RequestOccurredAtUtc = issuedAt
        };

        using (context.BeginScope(recreated))
        {
            Assert.Equal(requestId, context.Current!.RequestId);
            var owner = Owner(requestId);
            Assert.True(context.TryBindReservation(requestId, owner));
            Assert.True(context.TryConsume(requestId, owner, out _));
        }

        Assert.Null(context.Current);
    }

    [Fact]
    public void GATE_R1_Extra_ExpirationAtConsumptionIsRejectedAndRevoked()
    {
        var clock = new AdjustableTimeProvider();
        var context = new ProviderRequestAuthorizationContext(clock, SyntheticRequestPolicy.CreateEvaluator(clock));
        var authorization = new ProviderRequestAuthorization(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "SRE", "OpenAI",
            "gpt-6-luna", "Standard", 2048, false,
            clock.GetUtcNow(), clock.GetUtcNow().AddMinutes(1), clock.GetUtcNow());
        using var scope = context.BeginScope(authorization);
        var owner = Owner(authorization.RequestId);
        Assert.True(context.TryBindReservation(authorization.RequestId, owner));

        clock.Advance(TimeSpan.FromMinutes(1));

        Assert.False(context.TryConsume(authorization.RequestId, owner, out _));
        Assert.False(context.TryConsume(authorization.RequestId));
        Assert.Null(context.Current);
        Assert.False(context.TryConsume(authorization.RequestId));
    }

    private static Organization.Contracts.Financial.BudgetReservationHandle Owner(Guid requestId) =>
        new(Guid.NewGuid(), Guid.NewGuid(), requestId);

    private static ProviderRequestAuthorization Authorization(Guid requestId)
    {
        var now = DateTimeOffset.UtcNow;
        return new ProviderRequestAuthorization(
            requestId, Guid.NewGuid(), Guid.NewGuid(), "SRE", "OpenAI",
            "gpt-6-luna", "Standard", 2048, false, now, now.AddMinutes(2), now);
    }

    private sealed class AdjustableTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan duration) => _now = _now.Add(duration);
    }
}
