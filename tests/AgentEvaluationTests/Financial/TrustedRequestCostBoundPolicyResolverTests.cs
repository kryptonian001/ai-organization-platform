using System.Collections.Frozen;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Services.Financial;
using Organization.Contracts.Financial;

namespace AgentEvaluationTests.Financial;

public sealed class TrustedRequestCostBoundPolicyResolverTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 3, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ResolveSelectsOneEligibleExactPolicy()
    {
        var resolver = new RequestCostBoundPolicyResolver(
            [CreatePolicy(Now.AddHours(-1), Now.AddHours(1), Now.AddMinutes(-1))],
            new FixedTimeProvider(Now));

        var result = resolver.Resolve(new RequestCostBoundPolicyQuery(
            "OpenAI", "gpt-6-luna", "Standard", "USD"));

        Assert.Equal("OpenAI", result.CalculationPolicy.Provider);
        Assert.Equal("gpt-6-luna", result.CalculationPolicy.Model);
        Assert.Equal("Standard", result.CalculationPolicy.RequestedProcessingTier);
    }

    [Theory]
    [InlineData("OpenAI", "other-model", "Standard", "USD")]
    [InlineData("openai", "gpt-6-luna", "Standard", "USD")]
    [InlineData("OpenAI", "gpt-6-luna", "Fast", "USD")]
    [InlineData("OpenAI", "gpt-6-luna", "Standard", "EUR")]
    public void ResolveRejectsMismatchedQueryDimensions(
        string provider,
        string model,
        string tier,
        string currency)
    {
        var resolver = new RequestCostBoundPolicyResolver(
            [CreatePolicy(Now.AddHours(-1), Now.AddHours(1), Now.AddMinutes(-1))],
            new FixedTimeProvider(Now));

        Assert.Throws<InvalidOperationException>(() => resolver.Resolve(
            new RequestCostBoundPolicyQuery(provider, model, tier, currency)));
    }

    [Fact]
    public void ResolveRejectsExpiredFutureAndUnreviewedCoverage()
    {
        var policies = new[]
        {
            CreatePolicy(Now.AddHours(-2), Now.AddSeconds(-1), Now.AddMinutes(-1)),
            CreatePolicy(Now.AddSeconds(1), Now.AddHours(1), Now.AddMinutes(-1)),
            CreatePolicy(Now.AddHours(-1), Now.AddHours(1), Now.AddSeconds(1))
        };

        foreach (var policy in policies)
        {
            var resolver = new RequestCostBoundPolicyResolver(
                [policy],
                new FixedTimeProvider(Now));
            Assert.Throws<InvalidOperationException>(() => resolver.Resolve(
                new RequestCostBoundPolicyQuery("OpenAI", "gpt-6-luna", "Standard", "USD")));
        }
    }

    [Fact]
    public void ResolveRejectsAmbiguousEligiblePolicies()
    {
        var resolver = new RequestCostBoundPolicyResolver(
            [
                CreatePolicy(Now.AddHours(-1), Now.AddHours(1), Now.AddMinutes(-1)),
                CreatePolicy(Now.AddHours(-1), Now.AddHours(1), Now.AddMinutes(-1))
            ],
            new FixedTimeProvider(Now));

        Assert.Throws<InvalidOperationException>(() => resolver.Resolve(
            new RequestCostBoundPolicyQuery("OpenAI", "gpt-6-luna", "Standard", "USD")));
    }

    private static TrustedRequestCostBoundPolicy CreatePolicy(
        DateTimeOffset effectiveFrom,
        DateTimeOffset expiresAt,
        DateTimeOffset reviewedAt)
    {
        var policy = new RequestCostBoundPolicy(
            Guid.NewGuid(),
            "OpenAI",
            "gpt-6-luna",
            "Standard",
            "USD",
            16384,
            2048,
            1m,
            1m,
            0m,
            1,
            true,
            effectiveFrom,
            expiresAt,
            "synthetic-test-approval");
        var coverage = new RequestCostBoundCoverageEvidence(
            policy.PolicyId,
            policy.ApprovalReference,
            $"synthetic-policy-{policy.PolicyId:N}",
            Enum.GetValues<BillableCostDimension>().ToFrozenSet(),
            $"synthetic-coverage-{policy.PolicyId:N}",
            "synthetic-coverage-review",
            reviewedAt);
        return new TrustedRequestCostBoundPolicy(policy, coverage);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
