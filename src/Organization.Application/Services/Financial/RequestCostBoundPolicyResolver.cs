using Organization.Application.Interfaces.Financial;
using Organization.Contracts.Financial;

namespace Organization.Application.Services.Financial;

public sealed class RequestCostBoundPolicyResolver : IRequestCostBoundPolicyResolver
{
    private readonly TrustedRequestCostBoundPolicy[] _policies;
    private readonly TimeProvider _timeProvider;

    public RequestCostBoundPolicyResolver(
        IEnumerable<TrustedRequestCostBoundPolicy> policies,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(policies);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _policies = policies.ToArray();
        _timeProvider = timeProvider;
    }

    public TrustedRequestCostBoundPolicy Resolve(RequestCostBoundPolicyQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentException.ThrowIfNullOrWhiteSpace(query.Provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(query.Model);
        ArgumentException.ThrowIfNullOrWhiteSpace(query.RequestedProcessingTier);
        ArgumentException.ThrowIfNullOrWhiteSpace(query.Currency);

        var now = _timeProvider.GetUtcNow().ToUniversalTime();
        var eligible = _policies.Where(policy =>
        {
            var calculationPolicy = policy.CalculationPolicy;
            var coverage = policy.Coverage;
            return string.Equals(calculationPolicy.Provider, query.Provider, StringComparison.Ordinal) &&
                   string.Equals(calculationPolicy.Model, query.Model, StringComparison.Ordinal) &&
                   string.Equals(calculationPolicy.RequestedProcessingTier, query.RequestedProcessingTier, StringComparison.Ordinal) &&
                   string.Equals(calculationPolicy.Currency, query.Currency, StringComparison.Ordinal) &&
                   string.Equals(query.Currency, "USD", StringComparison.Ordinal) &&
                   calculationPolicy.BillingCoverageVerified &&
                   calculationPolicy.PolicyId != Guid.Empty &&
                   calculationPolicy.EffectiveFrom != default &&
                   calculationPolicy.ExpiresAt > calculationPolicy.EffectiveFrom &&
                   calculationPolicy.EffectiveFrom.ToUniversalTime() <= now &&
                   now < calculationPolicy.ExpiresAt.ToUniversalTime() &&
                   coverage.ReviewedAtUtc != default &&
                   coverage.ReviewedAtUtc.ToUniversalTime() <= now &&
                   coverage.BoundPolicyId == calculationPolicy.PolicyId &&
                   string.Equals(coverage.BoundPolicyApprovalReference, calculationPolicy.ApprovalReference, StringComparison.Ordinal) &&
                   Enum.GetValues<BillableCostDimension>().All(coverage.ReviewedDimensions.Contains) &&
                   !string.IsNullOrWhiteSpace(calculationPolicy.ApprovalReference) &&
                   !string.IsNullOrWhiteSpace(coverage.PolicyEvidenceIdentity) &&
                   !string.IsNullOrWhiteSpace(coverage.CoverageEvidenceReference) &&
                   !string.IsNullOrWhiteSpace(coverage.CoverageReviewApprovalReference);
        }).ToArray();

        return eligible.Length switch
        {
            1 => eligible[0],
            0 => throw new InvalidOperationException("No eligible trusted monetary-bound policy matches the request."),
            _ => throw new InvalidOperationException("Multiple eligible trusted monetary-bound policies match the request.")
        };
    }
}
