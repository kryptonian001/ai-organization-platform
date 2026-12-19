using System.Collections.Frozen;
using Organization.Contracts.Financial;
using Organization.Contracts.Security;
using Organization.Infrastructure.Financial;

namespace AgentEvaluationTests.Financial;

internal sealed class BudgetReservationStoreTestData
{
    public static readonly BudgetPeriod Period = new(2026, 3);
    public static readonly DateTimeOffset InitialTime = new(2026, 3, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid BoundPolicyId = Guid.Parse("d8a775d6-1542-4c14-8fcf-2d42aec285f1");

    public BudgetReservationStoreTestData(decimal organizationLimit = 0.004m,
        decimal employeeLimit = 0.002m, bool includeAprilPolicy = false)
    {
        Clock = new MutableBudgetTimeProvider(InitialTime);
        Mapping = new BudgetIdentityMapping("org-1",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["CTO"] = "employee-1",
                ["SRE"] = "employee-2"
            }, ["CTO", "SRE"]);
        var policies = new List<BudgetPolicyApprovalProvenance>
        {
            CreatePolicy(Period, organizationLimit, employeeLimit)
        };
        if (includeAprilPolicy)
            policies.Add(CreatePolicy(new BudgetPeriod(2026, 4), organizationLimit, employeeLimit));
        PolicyCollection = new ImmutableBudgetPolicyCollection("org-1", Mapping, policies);
        Policy = PolicyCollection.Policies.Single(x => x.Period == Period);
        Store = new InMemoryBudgetReservationStore(PolicyCollection, Clock);
    }

    public MutableBudgetTimeProvider Clock { get; }
    public BudgetIdentityMapping Mapping { get; }
    public ImmutableBudgetPolicyCollection PolicyCollection { get; }
    public BudgetPolicyApprovalProvenance Policy { get; }
    public InMemoryBudgetReservationStore Store { get; }
    public decimal BoundAmount => 0.001m;

    public BudgetReservationRequest CreateRequest(Guid? requestId = null, string agent = "CTO",
        DateTimeOffset? at = null, Guid? executionId = null, string? requestedRegion = null,
        string processingTier = "standard")
    {
        var now = (at ?? Clock.GetUtcNow()).ToUniversalTime();
        var request = requestId ?? Guid.NewGuid();
        var employee = Mapping.AgentToEmployee[agent];
        var occurred = now.AddSeconds(-60);
        var boundPolicy = new RequestCostBoundPolicy(BoundPolicyId, "SyntheticProvider", "synthetic-model",
            processingTier, "USD", 500, 500, 1m, 1m, 0m, 1, true,
            new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero), "synthetic-bound-approval");
        var boundInput = new RequestCostBoundInput(request, "SyntheticProvider", "synthetic-model", processingTier,
            500, 500, 1, true, true, true, occurred);
        var calculation = new Organization.Application.Services.Financial.RequestCostBoundCalculator()
            .Calculate(boundInput, boundPolicy);
        var verifiedInput = new InputTokenBound(InputTokenBoundStatus.Verified, 500,
            "synthetic-verifier", "synthetic-input-evidence", null);
        var monetary = new MonetaryBoundProvenance(boundPolicy, boundInput, calculation, verifiedInput,
            500, 1, "synthetic-bound-evidence", "synthetic-coverage-evidence",
            calculation.MaximumTotalCost ?? 0m);
        var period = BudgetPeriod.FromUtc(now);
        var budgetPolicy = PolicyCollection.TryGetPolicy(period, out var selectedPolicy) ? selectedPolicy : Policy;
        var correlation = new PreDispatchCorrelation(request, executionId ?? Guid.NewGuid(), Guid.NewGuid(),
            "org-1", employee, agent, "SyntheticProvider", "synthetic-model", processingTier, requestedRegion,
            "USD", occurred, now);
        return new BudgetReservationRequest(correlation, period, budgetPolicy, monetary, now);
    }

    public AuthorizationConsumptionEvidence CreateConsumption(BudgetReservationHandle owner,
        string? agent = null, DateTimeOffset? issued = null, DateTimeOffset? consumed = null,
        DateTimeOffset? expires = null,
        Organization.Application.Interfaces.Financial.IBudgetReservationStore? store = null)
    {
        var now = Clock.GetUtcNow();
        var entry = (store ?? Store).FindByRequestId(owner.RequestId)!;
        return new AuthorizationConsumptionEvidence(owner.RequestId, owner.ReservationId,
            agent ?? entry.Correlation.RegisteredAgentKey, entry.Correlation.Provider,
            entry.Correlation.RequestedModel, entry.Correlation.RequestedProcessingTier,
            issued ?? now.AddMinutes(-1), expires ?? now.AddMinutes(5), consumed ?? now);
    }

    private static BudgetPolicyApprovalProvenance CreatePolicy(BudgetPeriod period,
        decimal organizationLimit, decimal employeeLimit) => new(
        Guid.NewGuid(), $"synthetic-budget-evidence-{period.Year}-{period.Month}", "org-1", period,
        "USD", organizationLimit,
        new Dictionary<string, decimal>(StringComparer.Ordinal)
        {
            ["employee-1"] = employeeLimit,
            ["employee-2"] = employeeLimit
        }.ToFrozenDictionary(StringComparer.Ordinal),
        "Synthetic CEO approval fixture", period.StartUtc, $"synthetic-budget-approval-{period.Year}-{period.Month}",
        period.StartUtc, period.EndExclusiveUtc ?? DateTimeOffset.MaxValue,
        "synthetic-host-policy-fixture", true, false);
}

internal sealed class MutableBudgetTimeProvider(DateTimeOffset initial) : TimeProvider
{
    private DateTimeOffset _now = initial;
    public override DateTimeOffset GetUtcNow() => _now;
    public void SetUtcNow(DateTimeOffset value) => _now = value.ToUniversalTime();
    public void Advance(TimeSpan amount) => _now = _now.Add(amount);
}
