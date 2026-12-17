using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;

namespace Organization.Application.Services.Financial;

public sealed class TrustedBudgetSettlementService(
    IBudgetReservationStore store,
    IUsageRecorder usageRecorder,
    IActualUsageCostCalculator calculator,
    ImmutableBudgetPolicyCollection policies,
    TimeProvider timeProvider) : ITrustedBudgetSettlementService
{
    public BudgetSettlementResult SettleRecordedUsage(Guid requestId)
    {
        if (requestId == Guid.Empty)
            throw new ArgumentException("Request identity is required.", nameof(requestId));

        var reservation = store.FindByRequestId(requestId);
        if (reservation is null)
            return new(BudgetSettlementDisposition.Rejected, requestId, null, null, 0m, null, "reservation-not-found");

        var records = usageRecorder.GetRecords().Where(x => x.RequestId == requestId).Take(2).ToArray();
        if (records.Length != 1)
            return Unresolved(reservation, records.Length == 0 ? "usage-unavailable" : "usage-incomplete");

        var usage = records[0];
        var correlation = reservation.Correlation;
        var now = timeProvider.GetUtcNow().ToUniversalTime();
        if (reservation.DispatchAuthorizedAtUtc is not DateTimeOffset dispatch ||
            usage.Status != UsageExecutionStatus.Completed ||
            !policies.IdentityMapping.AgentToEmployee.ContainsKey(usage.AgentName) ||
            !policies.IdentityMapping.TryResolveEmployeeId(usage.AgentName, out var employeeId) ||
            usage.RequestId != correlation.RequestId || usage.ExecutionId != correlation.ExecutionId ||
            usage.AssignmentId != correlation.AssignmentId || usage.AgentName != correlation.RegisteredAgentKey ||
            usage.EmployeeIdentity != employeeId || employeeId != correlation.EmployeeId ||
            usage.OrganizationIdentity != policies.TrustedOrganizationId || usage.OrganizationIdentity != correlation.OrganizationId ||
            usage.Provider != correlation.Provider || usage.RequestedModel != correlation.RequestedModel ||
            usage.RequestedProcessingTier != correlation.RequestedProcessingTier ||
            usage.PricingRegion != correlation.RequestedRegion || usage.Currency != "USD" || correlation.Currency != "USD" ||
            usage.StartedAt == default || usage.StartedAt.ToUniversalTime() != correlation.RequestOccurredAtUtc.ToUniversalTime() ||
            usage.CompletedAt == default || usage.CompletedAt < usage.StartedAt || usage.Duration < TimeSpan.Zero ||
            usage.CompletedAt.ToUniversalTime() < dispatch.ToUniversalTime() || usage.CompletedAt.ToUniversalTime() > now)
            return Unresolved(reservation, "usage-incomplete");

        var actual = calculator.Calculate(usage, now);
        if (!FinancialUsageCostRecordValidator.MatchesUsage(usage, actual, out _) ||
            !FinancialUsageCostRecordValidator.TryValidate(actual, out _) ||
            actual.Status is not (UsageCostStatus.Calculated or UsageCostStatus.KnownZero) ||
            actual.PricingId is not Guid pricingId || pricingId == Guid.Empty || actual.Currency != "USD" ||
            actual.TotalCost is not decimal total ||
            (actual.Status == UsageCostStatus.KnownZero ? total != 0m : total <= 0m) ||
            actual.CalculatedAt.ToUniversalTime() != now)
            return Unresolved(reservation, "unknown-usage");

        var evidence = new BudgetSettlementEvidence(
            reservation.ReservationId, requestId, usage, actual, pricingId.ToString("D"),
            actual.Status.ToString(), "USD", total, actual.CalculatedAt.ToUniversalTime(),
            $"usage:{requestId:D}", "Original recorded usage and trusted actual calculator.");
        return store.Settle(evidence);
    }

    public BudgetOperationResult PreserveUnresolved(Guid requestId, string reasonCode) =>
        store.MarkUnresolved(requestId, reasonCode);

    private BudgetSettlementResult Unresolved(BudgetReservationSnapshot reservation, string reasonCode)
    {
        if (reservation.Status is BudgetReservationStatus.Reserved or BudgetReservationStatus.Released or BudgetReservationStatus.Settled)
            return new(BudgetSettlementDisposition.Rejected, reservation.Correlation.RequestId,
                reservation.ReservationId, null, reservation.DisputeExposure, null, reasonCode);

        var result = PreserveUnresolved(reservation.Correlation.RequestId, reasonCode);
        return new(result.Succeeded ? BudgetSettlementDisposition.Unresolved : BudgetSettlementDisposition.OperationalFailure,
            reservation.Correlation.RequestId, reservation.ReservationId, null, reservation.DisputeExposure, null, reasonCode);
    }
}
