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

        var records = usageRecorder.GetRecords().Where(x => x.RequestId == requestId).ToArray();
        if (records.Length == 0 || (reservation.AcceptedActual is null && records.Length != 1))
            return Unresolved(reservation, records.Length == 0 ? "usage-unavailable" : "usage-incomplete");

        var now = timeProvider.GetUtcNow().ToUniversalTime();
        if (reservation.AcceptedActual is null)
        {
            var evidence = CreateEvidence(reservation, records[0], now, out var reason);
            return evidence is null ? Unresolved(reservation, reason) : store.Settle(evidence);
        }

        var accepted = reservation.AcceptedActual.ActualRecord;
        var candidates = new List<BudgetSettlementEvidence>();
        var hasUnqualifiedEvidence = false;
        BudgetSettlementEvidence? acceptedReplay = null;
        foreach (var usage in records)
        {
            var evidence = CreateEvidence(reservation, usage, now, out _);
            if (evidence is null)
            {
                hasUnqualifiedEvidence = true;
                continue;
            }
            if (accepted.IsFinanciallyEquivalentTo(evidence.ActualRecord))
                acceptedReplay ??= evidence;
            else if (!candidates.Any(candidate => candidate.ActualRecord.IsFinanciallyEquivalentTo(evidence.ActualRecord)))
                candidates.Add(evidence);
        }

        BudgetSettlementResult? result = null;
        foreach (var candidate in candidates)
        {
            result = store.Settle(candidate);
            if (result.Disposition is BudgetSettlementDisposition.Rejected or BudgetSettlementDisposition.OperationalFailure)
                return result;
        }
        if (hasUnqualifiedEvidence)
            return Unresolved(reservation, "usage-incomplete");
        return result ?? (acceptedReplay is null
            ? Unresolved(reservation, "usage-incomplete")
            : store.Settle(acceptedReplay));
    }

    private BudgetSettlementEvidence? CreateEvidence(BudgetReservationSnapshot reservation,
        TokenUsageRecord usage, DateTimeOffset now, out string reason)
    {
        var correlation = reservation.Correlation;
        reason = "usage-incomplete";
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
            return null;

        reason = "unknown-usage";
        var actual = calculator.Calculate(usage, now);
        if (!FinancialUsageCostRecordValidator.MatchesUsage(usage, actual, out _) ||
            !FinancialUsageCostRecordValidator.TryValidate(actual, out _) ||
            actual.Status is not (UsageCostStatus.Calculated or UsageCostStatus.KnownZero) ||
            actual.PricingId is not Guid pricingId || pricingId == Guid.Empty || actual.Currency != "USD" ||
            actual.TotalCost is not decimal total ||
            (actual.Status == UsageCostStatus.KnownZero ? total != 0m : total <= 0m) ||
            actual.CalculatedAt.ToUniversalTime() != now)
            return null;

        return new BudgetSettlementEvidence(
            reservation.ReservationId, correlation.RequestId, usage, actual, pricingId.ToString("D"),
            actual.Status.ToString(), "USD", total, actual.CalculatedAt.ToUniversalTime(),
            $"usage:{correlation.RequestId:D}", "Original recorded usage and trusted actual calculator.");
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
