using System.Collections.Frozen;
using Organization.Contracts.Security;
using Organization.Contracts.Usage;

namespace Organization.Contracts.Financial;

public readonly record struct BudgetPeriod : IComparable<BudgetPeriod>
{
    private readonly bool _valid;

    public BudgetPeriod(int year, int month)
    {
        if (year is < 1 or > 9999) throw new ArgumentOutOfRangeException(nameof(year));
        if (month is < 1 or > 12) throw new ArgumentOutOfRangeException(nameof(month));
        Year = year;
        Month = month;
        _valid = true;
    }

    public int Year { get; }
    public int Month { get; }
    public bool IsValid => _valid;
    public DateTimeOffset StartUtc { get { EnsureValid(); return new(Year, Month, 1, 0, 0, 0, TimeSpan.Zero); } }
    public DateTimeOffset? EndExclusiveUtc
    {
        get
        {
            EnsureValid();
            if (Year == 9999 && Month == 12) return null;
            return Month == 12 ? new(Year + 1, 1, 1, 0, 0, 0, TimeSpan.Zero)
                : new(Year, Month + 1, 1, 0, 0, 0, TimeSpan.Zero);
        }
    }

    public void EnsureValid()
    {
        if (!_valid || Year is < 1 or > 9999 || Month is < 1 or > 12)
            throw new InvalidOperationException("Default or malformed budget period.");
    }

    public bool Contains(DateTimeOffset value)
    {
        EnsureValid();
        var utc = value.ToUniversalTime();
        return utc.Year == Year && utc.Month == Month;
    }

    public int CompareTo(BudgetPeriod other)
    {
        EnsureValid();
        other.EnsureValid();
        var yearComparison = Year.CompareTo(other.Year);
        return yearComparison != 0 ? yearComparison : Month.CompareTo(other.Month);
    }

    public static BudgetPeriod FromUtc(DateTimeOffset value)
    {
        var utc = value.ToUniversalTime();
        return new(utc.Year, utc.Month);
    }
}

public sealed class BudgetIdentityMapping
{
    public BudgetIdentityMapping(string organizationId,
        IEnumerable<KeyValuePair<string, string>> agentToEmployee,
        IEnumerable<string> registeredAgentKeys)
    {
        ArgumentNullException.ThrowIfNull(agentToEmployee);
        ArgumentNullException.ThrowIfNull(registeredAgentKeys);
        var normalizedOrganizationId = NormalizeIdentity(organizationId);
        var pairs = agentToEmployee.Select(x => new KeyValuePair<string, string>(
            NormalizeIdentity(x.Key), NormalizeIdentity(x.Value))).ToArray();
        var keys = registeredAgentKeys.Select(NormalizeIdentity).ToArray();
        if (pairs.Length == 0 || pairs.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count() != pairs.Length ||
            pairs.Select(x => x.Value).Distinct(StringComparer.Ordinal).Count() != pairs.Length ||
            keys.Distinct(StringComparer.Ordinal).Count() != keys.Length ||
            !pairs.Select(x => x.Key).ToHashSet(StringComparer.Ordinal).SetEquals(keys))
            throw new ArgumentException("Agent mapping must be complete, normalized, and one-to-one.", nameof(agentToEmployee));

        OrganizationId = normalizedOrganizationId;
        AgentToEmployee = pairs.ToFrozenDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        EmployeeIds = pairs.Select(x => x.Value).ToFrozenSet(StringComparer.Ordinal);
    }

    public string OrganizationId { get; }
    public FrozenDictionary<string, string> AgentToEmployee { get; }
    public FrozenSet<string> EmployeeIds { get; }

    public bool TryResolveEmployeeId(string key, out string employeeId)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            employeeId = string.Empty;
            return false;
        }
        try
        {
            return AgentToEmployee.TryGetValue(NormalizeIdentity(key), out employeeId!);
        }
        catch (ArgumentException)
        {
            employeeId = string.Empty;
            return false;
        }
    }

    internal static string NormalizeIdentity(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        var normalized = value.Trim().Normalize(System.Text.NormalizationForm.FormC);
        if (normalized.Length == 0 || normalized.Any(char.IsControl))
            throw new ArgumentException("Identity contains no value or a control character.", nameof(value));
        return normalized;
    }
}

public sealed record BudgetPolicyApprovalProvenance(
    Guid PolicyId, string PolicyEvidenceIdentity, string OrganizationId, BudgetPeriod Period,
    string Currency, decimal OrganizationLimit, FrozenDictionary<string, decimal> EmployeeAllocations,
    string ApprovalAuthorityIdentity, DateTimeOffset ApprovedAtUtc, string ApprovalReference,
    DateTimeOffset EffectiveFromUtc, DateTimeOffset EffectiveUntilUtc,
    string TrustedConfigurationEvidenceReference, bool IsSynthetic, bool ProductionAuthorized);

public sealed class ImmutableBudgetPolicyCollection
{
    private readonly FrozenDictionary<BudgetPeriod, BudgetPolicyApprovalProvenance> _periods;

    public ImmutableBudgetPolicyCollection(string trustedOrganizationId, BudgetIdentityMapping mapping,
        IEnumerable<BudgetPolicyApprovalProvenance> policies)
    {
        trustedOrganizationId = BudgetIdentityMapping.NormalizeIdentity(trustedOrganizationId);
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(policies);
        if (!StringComparer.Ordinal.Equals(mapping.OrganizationId, trustedOrganizationId))
            throw new ArgumentException("Mapping is for another organization.", nameof(mapping));

        var items = policies.Select(ValidateAndFreeze).ToArray();
        if (items.Length == 0 || items.Any(x => !StringComparer.Ordinal.Equals(x.OrganizationId, trustedOrganizationId)) ||
            items.Select(x => x.PolicyId).Distinct().Count() != items.Length ||
            items.Select(x => x.PolicyEvidenceIdentity).Distinct(StringComparer.Ordinal).Count() != items.Length ||
            items.Select(x => x.ApprovalReference).Distinct(StringComparer.Ordinal).Count() != items.Length ||
            items.Select(x => x.Period).Distinct().Count() != items.Length)
            throw new ArgumentException("Policy set is empty, cross-organization, or contains duplicate identity/month.", nameof(policies));
        if (items.Any(x => !x.EmployeeAllocations.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(mapping.EmployeeIds)))
            throw new ArgumentException("Policy allocation identities differ from trusted employee map.", nameof(policies));

        _periods = items.ToFrozenDictionary(x => x.Period);
        TrustedOrganizationId = trustedOrganizationId;
        IdentityMapping = mapping;
    }

    public string TrustedOrganizationId { get; }
    public BudgetIdentityMapping IdentityMapping { get; }
    public IReadOnlyCollection<BudgetPolicyApprovalProvenance> Policies => _periods.Values;

    public BudgetPolicyApprovalProvenance ResolveForAdmission(string organizationId,
        BudgetPeriod period, DateTimeOffset admissionAtUtc)
    {
        period.EnsureValid();
        var now = admissionAtUtc.ToUniversalTime();
        if (!StringComparer.Ordinal.Equals(organizationId, TrustedOrganizationId))
            throw new InvalidOperationException("Wrong organization.");
        if (!period.Contains(now)) throw new ArgumentException("Admission is outside selected UTC period.", nameof(admissionAtUtc));
        if (!_periods.TryGetValue(period, out var policy)) throw new InvalidOperationException("No approved policy for period.");
        if (now < policy.ApprovedAtUtc || now < policy.EffectiveFromUtc || now >= policy.EffectiveUntilUtc)
            throw new InvalidOperationException("Policy is not approved and effective at admission.");
        return policy;
    }

    public bool TryGetPolicy(BudgetPeriod period, out BudgetPolicyApprovalProvenance policy)
    {
        period.EnsureValid();
        return _periods.TryGetValue(period, out policy!);
    }

    private static BudgetPolicyApprovalProvenance ValidateAndFreeze(BudgetPolicyApprovalProvenance policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        policy.Period.EnsureValid();
        ArgumentNullException.ThrowIfNull(policy.EmployeeAllocations);
        ArgumentException.ThrowIfNullOrWhiteSpace(policy.PolicyEvidenceIdentity);
        var organizationId = BudgetIdentityMapping.NormalizeIdentity(policy.OrganizationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(policy.Currency);
        var allocationPairs = policy.EmployeeAllocations.Select(x => new KeyValuePair<string, decimal>(
            BudgetIdentityMapping.NormalizeIdentity(x.Key), x.Value)).ToArray();
        if (allocationPairs.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count() != allocationPairs.Length)
            throw new ArgumentException("Employee allocation identities collide after normalization.", nameof(policy));
        ArgumentException.ThrowIfNullOrWhiteSpace(policy.ApprovalAuthorityIdentity);
        ArgumentException.ThrowIfNullOrWhiteSpace(policy.ApprovalReference);
        ArgumentException.ThrowIfNullOrWhiteSpace(policy.TrustedConfigurationEvidenceReference);
        if (policy.PolicyId == Guid.Empty || policy.Currency != "USD" || policy.OrganizationLimit < 0m ||
            policy.ApprovedAtUtc == default || policy.EffectiveFromUtc == default ||
            policy.EffectiveUntilUtc <= policy.EffectiveFromUtc ||
            !policy.Period.Contains(policy.EffectiveFromUtc) ||
            (policy.Period.EndExclusiveUtc is { } end && policy.EffectiveUntilUtc > end) || policy.ProductionAuthorized)
            throw new ArgumentException("Invalid budget policy; production authorization is prohibited.", nameof(policy));

        decimal total = 0m;
        checked
        {
            foreach (var allocation in policy.EmployeeAllocations)
            {
                if (string.IsNullOrWhiteSpace(allocation.Key) || allocation.Value < 0m)
                    throw new ArgumentException("Invalid employee allocation.", nameof(policy));
                total += allocation.Value;
            }
        }
        if (total > policy.OrganizationLimit)
            throw new ArgumentException("Allocations exceed organization limit.", nameof(policy));

        return policy with
        {
            ApprovedAtUtc = policy.ApprovedAtUtc.ToUniversalTime(),
            EffectiveFromUtc = policy.EffectiveFromUtc.ToUniversalTime(),
            EffectiveUntilUtc = policy.EffectiveUntilUtc.ToUniversalTime(),
            OrganizationId = organizationId,
            EmployeeAllocations = allocationPairs.ToFrozenDictionary(StringComparer.Ordinal)
        };
    }
}

public enum BillableCostDimension
{
    Endpoint = 1, Region = 2, ProcessingTier = 3, OrdinaryInput = 4, CachedInput = 5,
    CacheWriteAndRetention = 6, OutputAndReasoning = 7, ModalityAndRendering = 8,
    ToolAndAttemptFees = 9, RetryAndAttemptCount = 10, BackgroundOrContinuation = 11,
    AccountPremiumAndTax = 12, CurrencyAndRates = 13
}

public sealed record RequestCostBoundCoverageEvidence(Guid BoundPolicyId, string BoundPolicyApprovalReference,
    string PolicyEvidenceIdentity, FrozenSet<BillableCostDimension> ReviewedDimensions,
    string CoverageEvidenceReference, string CoverageReviewApprovalReference, DateTimeOffset ReviewedAtUtc);

public sealed class TrustedRequestCostBoundPolicy
{
    public TrustedRequestCostBoundPolicy(RequestCostBoundPolicy calculationPolicy, RequestCostBoundCoverageEvidence coverage)
    {
        ArgumentNullException.ThrowIfNull(calculationPolicy);
        ArgumentNullException.ThrowIfNull(coverage);
        ArgumentNullException.ThrowIfNull(coverage.ReviewedDimensions);
        if (calculationPolicy.PolicyId == Guid.Empty || coverage.BoundPolicyId != calculationPolicy.PolicyId ||
            !StringComparer.Ordinal.Equals(coverage.BoundPolicyApprovalReference, calculationPolicy.ApprovalReference))
            throw new ArgumentException("Coverage evidence does not match policy.", nameof(coverage));
        ArgumentException.ThrowIfNullOrWhiteSpace(coverage.PolicyEvidenceIdentity);
        ArgumentException.ThrowIfNullOrWhiteSpace(coverage.CoverageEvidenceReference);
        ArgumentException.ThrowIfNullOrWhiteSpace(coverage.CoverageReviewApprovalReference);
        if (coverage.ReviewedAtUtc == default || coverage.ReviewedDimensions.Any(x => !Enum.IsDefined(x)) ||
            Enum.GetValues<BillableCostDimension>().Except(coverage.ReviewedDimensions).Any())
            throw new ArgumentException("Coverage evidence is incomplete.", nameof(coverage));
        CalculationPolicy = calculationPolicy;
        Coverage = coverage with { ReviewedAtUtc = coverage.ReviewedAtUtc.ToUniversalTime(),
            ReviewedDimensions = coverage.ReviewedDimensions.ToFrozenSet() };
    }

    public RequestCostBoundPolicy CalculationPolicy { get; }
    public RequestCostBoundCoverageEvidence Coverage { get; }
}

public sealed record BudgetReservationHandle(Guid ReservationId, Guid OwnerToken, Guid RequestId)
{
    public void EnsureValid()
    {
        if (ReservationId == Guid.Empty || OwnerToken == Guid.Empty || RequestId == Guid.Empty)
            throw new InvalidOperationException("Invalid owner capability.");
    }
}

public sealed record UsageExecutionContextSnapshot(Guid? ExecutionId, Guid? AssignmentId);
public sealed record PreDispatchCorrelation(Guid RequestId, Guid? ExecutionId, Guid? AssignmentId,
    string OrganizationId, string EmployeeId, string RegisteredAgentKey, string Provider,
    string RequestedModel, string RequestedProcessingTier, string? RequestedRegion, string Currency,
    DateTimeOffset RequestOccurredAtUtc, DateTimeOffset AdmittedAtUtc);
public sealed record MonetaryBoundProvenance(RequestCostBoundPolicy Policy, RequestCostBoundInput CalculationInput,
    RequestCostBoundResult CalculationResult, InputTokenBound VerifiedInputAssessment,
    long EnforcedMaximumOutputTokens, int VerifiedMaximumAttempts, string PolicyEvidenceIdentity,
    string CoverageEvidenceReference, decimal ConservativeBoundAmount);
public sealed record BudgetReservationRequest(PreDispatchCorrelation Correlation, BudgetPeriod Period,
    BudgetPolicyApprovalProvenance BudgetPolicy, MonetaryBoundProvenance MonetaryBound,
    DateTimeOffset AdmissionAtUtc);

public enum BudgetReservationStatus { Reserved = 1, Dispatched = 2, Unresolved = 3, Settled = 4, Released = 5 }
public enum BudgetReservationDisposition { Created = 1, Rejected = 2, DuplicateRequest = 3, Conflict = 4, SuspendedScope = 5, MissingPolicy = 6, InsufficientCapacity = 7, InvalidRequest = 8, OperationalFailure = 9 }
public sealed record BudgetReservationResult(BudgetReservationDisposition Disposition,
    BudgetReservationHandle? OwnerHandle, Guid? ReservationId, string Reason)
{
    public bool Created => Disposition == BudgetReservationDisposition.Created && OwnerHandle is not null;
}

public sealed record AuthorizationConsumptionEvidence(Guid RequestId, Guid ReservationId,
    string AgentName, string Provider, string Model, string ProcessingTier,
    DateTimeOffset IssuedAtUtc, DateTimeOffset ExpiresAtUtc, DateTimeOffset ConsumedAtUtc)
{
    public void EnsureValid()
    {
        if (RequestId == Guid.Empty || ReservationId == Guid.Empty || string.IsNullOrWhiteSpace(AgentName) ||
            string.IsNullOrWhiteSpace(Provider) || string.IsNullOrWhiteSpace(Model) || string.IsNullOrWhiteSpace(ProcessingTier) ||
            IssuedAtUtc == default || ExpiresAtUtc <= IssuedAtUtc || ConsumedAtUtc < IssuedAtUtc || ConsumedAtUtc >= ExpiresAtUtc)
            throw new InvalidOperationException("Invalid authorization consumption evidence.");
    }
}

public enum DispatchDisposition { AuthorizedFirstDispatch = 1, AlreadyDispatched = 2, InvalidReservationState = 3, InvalidOwnership = 4, AuthorizationNotConsumed = 5, AuthorizationMismatch = 6, AuthorizationExpired = 7, SuspendedScope = 8, OperationalFailure = 9 }
public sealed class DispatchAuthorizationResult
{
    public DispatchAuthorizationResult(DispatchDisposition disposition, Guid reservationId, Guid requestId,
        DateTimeOffset evaluatedAtUtc, string? reason)
    {
        if (!Enum.IsDefined(disposition) || reservationId == Guid.Empty || requestId == Guid.Empty || evaluatedAtUtc == default)
            throw new ArgumentException("Invalid dispatch result.");
        Disposition = disposition;
        ReservationId = reservationId;
        RequestId = requestId;
        EvaluatedAtUtc = evaluatedAtUtc.ToUniversalTime();
        Reason = reason;
    }
    public DispatchDisposition Disposition { get; }
    public Guid ReservationId { get; }
    public Guid RequestId { get; }
    public DateTimeOffset EvaluatedAtUtc { get; }
    public string? Reason { get; }
    public bool MayTransmit => Disposition == DispatchDisposition.AuthorizedFirstDispatch;
}

public enum BudgetOperationDisposition { Succeeded = 1, Duplicate = 2, Rejected = 3, InvalidState = 4, InvalidOwnership = 5, SuspendedScope = 6, OperationalFailure = 7 }
public sealed record BudgetOperationResult(BudgetOperationDisposition Disposition, Guid RequestId, Guid? ReservationId, string Reason)
{
    public bool Succeeded => Disposition is BudgetOperationDisposition.Succeeded or BudgetOperationDisposition.Duplicate;
}

public sealed record ProviderDispatchObservation(Guid RequestId, string? ProviderRequestId,
    string? ProviderCompletionId, string? ObservedModel, string? ObservedProcessingTier,
    string? ObservedRegion, string? StreamingTerminalEvidenceReference, string? UsageEvidenceReference,
    DateTimeOffset ObservedAtUtc);
public sealed record BudgetSettlementEvidence(Guid ReservationId, Guid RequestId,
    TokenUsageRecord OriginalUsageRecord, UsageCostRecord ActualRecord, string PricingSnapshotIdentity,
    string ValidatedFinancialStatus, string Currency, decimal AuthoritativeTotal,
    DateTimeOffset CalculatedAtUtc, string EvidenceReference, string Limitations);
public enum BudgetSettlementDisposition
{
    Settled = 1, KnownZero = 2, Unresolved = 3, OverBoundIncident = 4, IdenticalDuplicate = 5,
    ConflictingEvidence = 6, Rejected = 7, SuspendedScope = 8, OperationalFailure = 9,
    EquivalentConflictReplay = 10, ConflictProtectionIncreased = 11, ConflictQualificationUpdated = 12
}
public sealed record BudgetSettlementResult(BudgetSettlementDisposition Disposition,
    Guid RequestId, Guid? ReservationId, decimal? AcceptedActualAmount,
    decimal DisputeProtectionAmount, Guid? IncidentId, string Reason)
{
    public bool Settled => AcceptedActualAmount is not null &&
        Disposition is BudgetSettlementDisposition.Settled or BudgetSettlementDisposition.KnownZero or
            BudgetSettlementDisposition.OverBoundIncident or BudgetSettlementDisposition.IdenticalDuplicate;
}

public sealed record SettlementConflictEvidence(Guid ConflictId, Guid ReservationId, Guid RequestId,
    BudgetSettlementEvidence? AcceptedSettlement, UsageCostRecord? ConflictingActualRecord,
    string? ConflictingEvidenceReference, DateTimeOffset DetectedAtUtc,
    decimal DisputedProtectionAmount, Guid IncidentId, string DeduplicationIdentity,
    BudgetSettlementEvidence? OriginalCandidateEvidence = null,
    BudgetSettlementEvidence? QualifyingEvidence = null,
    DateTimeOffset? QualificationEstablishedAtUtc = null);
public sealed record BudgetFinancialIncident(Guid IncidentId, Guid ReservationId, Guid RequestId,
    string OrganizationId, string EmployeeId, string Kind, string EvidenceIdentity,
    DateTimeOffset DetectedAtUtc, bool IsOpen, bool OrganizationSuspended, bool EmployeeSuspended);
public sealed record IncidentResolutionEvidence(Guid IncidentId, Guid ReservationId, Guid RequestId,
    string ApprovalAuthorityIdentity, string ApprovalReference, DateTimeOffset ApprovedAtUtc,
    string QualifyingEvidenceReference, string? AccountingAdjustmentReference,
    string SuspensionDisposition, string ResolutionIdentity);

public sealed record FinancialExposureComponents(decimal SettledAmount, decimal CurrentOutstanding,
    decimal PriorPeriodCarry, decimal DisputeExposure)
{
    public decimal Available(decimal limit)
    {
        if (limit < 0m || SettledAmount < 0m || CurrentOutstanding < 0m || PriorPeriodCarry < 0m || DisputeExposure < 0m)
            throw new ArgumentOutOfRangeException(nameof(limit));
        return checked(limit - SettledAmount - CurrentOutstanding - PriorPeriodCarry - DisputeExposure);
    }
}

public sealed class BudgetReservationSnapshot
{
    public BudgetReservationSnapshot(Guid reservationId, PreDispatchCorrelation correlation,
        BudgetPeriod originalPeriod, BudgetPeriod exposureEvaluationPeriod,
        BudgetPolicyApprovalProvenance budgetPolicy, MonetaryBoundProvenance monetaryBound,
        BudgetReservationStatus status, AuthorizationConsumptionEvidence? consumption,
        IEnumerable<ProviderDispatchObservation> observations, BudgetSettlementEvidence? acceptedActual,
        decimal currentOutstanding, decimal priorPeriodCarry, decimal disputeExposure,
        IEnumerable<SettlementConflictEvidence> conflicts, IEnumerable<BudgetFinancialIncident> incidents,
        IEnumerable<IncidentResolutionEvidence> resolutions,
        IEnumerable<BudgetSettlementEvidence>? unacceptedSettlementEvidence = null,
        DateTimeOffset? wallClockObservedAtUtc = null, DateTimeOffset? financialTimeWatermarkUtc = null,
        DateTimeOffset? dispatchAuthorizedAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(correlation);
        ArgumentNullException.ThrowIfNull(budgetPolicy);
        ArgumentNullException.ThrowIfNull(monetaryBound);
        ArgumentNullException.ThrowIfNull(observations);
        ArgumentNullException.ThrowIfNull(conflicts);
        ArgumentNullException.ThrowIfNull(incidents);
        ArgumentNullException.ThrowIfNull(resolutions);
        originalPeriod.EnsureValid();
        exposureEvaluationPeriod.EnsureValid();
        var observationItems = observations.ToArray();
        var conflictItems = conflicts.ToArray();
        var incidentItems = incidents.ToArray();
        var resolutionItems = resolutions.ToArray();
        var unacceptedItems = (unacceptedSettlementEvidence ?? Array.Empty<BudgetSettlementEvidence>()).ToArray();
        if (reservationId == Guid.Empty || correlation.RequestId == Guid.Empty || !Enum.IsDefined(status) ||
            correlation.AdmittedAtUtc == default || correlation.RequestOccurredAtUtc == default ||
            correlation.RequestOccurredAtUtc > correlation.AdmittedAtUtc ||
            budgetPolicy.Period != originalPeriod || budgetPolicy.OrganizationId != correlation.OrganizationId ||
            budgetPolicy.ApprovedAtUtc > correlation.AdmittedAtUtc || budgetPolicy.EffectiveFromUtc > correlation.AdmittedAtUtc ||
            budgetPolicy.EffectiveUntilUtc <= correlation.AdmittedAtUtc ||
            !budgetPolicy.EmployeeAllocations.ContainsKey(correlation.EmployeeId) ||
            monetaryBound.Policy is null || monetaryBound.CalculationInput is null || monetaryBound.CalculationResult is null ||
            monetaryBound.CalculationResult.RequestId != correlation.RequestId ||
            monetaryBound.CalculationInput.RequestId != correlation.RequestId ||
            monetaryBound.CalculationResult.PolicyId != monetaryBound.Policy.PolicyId ||
            monetaryBound.CalculationResult.Status != RequestCostBoundStatus.Bounded ||
            monetaryBound.ConservativeBoundAmount <= 0m ||
            monetaryBound.CalculationResult.MaximumTotalCost != monetaryBound.ConservativeBoundAmount ||
            currentOutstanding < 0m || priorPeriodCarry < 0m || disputeExposure < 0m ||
            (currentOutstanding > 0m && priorPeriodCarry > 0m) ||
            (disputeExposure > 0m && (currentOutstanding > 0m || priorPeriodCarry > 0m)))
            throw new ArgumentException("Invalid reservation snapshot, provenance, or exposure accounting.");
        if (acceptedActual is not null && status != BudgetReservationStatus.Settled ||
            status == BudgetReservationStatus.Settled && acceptedActual is null ||
            acceptedActual is not null && (acceptedActual.RequestId != correlation.RequestId ||
                acceptedActual.ReservationId != reservationId || acceptedActual.AuthoritativeTotal < 0m))
            throw new ArgumentException("Accepted actual evidence contradicts reservation lifecycle.");
        if (consumption is not null && (consumption.RequestId != correlation.RequestId ||
            consumption.ReservationId != reservationId))
            throw new ArgumentException("Authorization consumption evidence contradicts reservation identity.");
        if (conflictItems.Any(x => x.ConflictId == Guid.Empty || x.ReservationId != reservationId ||
            x.RequestId != correlation.RequestId || x.IncidentId == Guid.Empty ||
            x.DisputedProtectionAmount < monetaryBound.ConservativeBoundAmount ||
            string.IsNullOrWhiteSpace(x.DeduplicationIdentity)) ||
            conflictItems.Select(x => x.DeduplicationIdentity).Distinct(StringComparer.Ordinal).Count() != conflictItems.Length)
            throw new ArgumentException("Settlement conflict provenance or protection is inconsistent.");
        var hasDispute = conflictItems.Length > 0;
        var active = status is BudgetReservationStatus.Reserved or BudgetReservationStatus.Dispatched or BudgetReservationStatus.Unresolved;
        var exposureApplies = originalPeriod.CompareTo(exposureEvaluationPeriod) <= 0;
        var expectedCurrent = active && !hasDispute && originalPeriod == exposureEvaluationPeriod ? monetaryBound.ConservativeBoundAmount : 0m;
        var expectedCarry = active && !hasDispute && originalPeriod.CompareTo(exposureEvaluationPeriod) < 0 ? monetaryBound.ConservativeBoundAmount : 0m;
        var expectedDispute = hasDispute && exposureApplies ? conflictItems.Max(x => x.DisputedProtectionAmount) : 0m;
        if (currentOutstanding != expectedCurrent || priorPeriodCarry != expectedCarry || disputeExposure != expectedDispute ||
            status == BudgetReservationStatus.Released && (acceptedActual is not null || hasDispute) ||
            incidentItems.Any(x => x.IncidentId == Guid.Empty || x.ReservationId != reservationId ||
                x.RequestId != correlation.RequestId || x.OrganizationId != correlation.OrganizationId || x.EmployeeId != correlation.EmployeeId) ||
            resolutionItems.Any(x => x.IncidentId == Guid.Empty || x.ReservationId != reservationId || x.RequestId != correlation.RequestId) ||
            unacceptedItems.Any(x => x.ReservationId != reservationId || x.RequestId != correlation.RequestId ||
                x.ActualRecord is null || x.OriginalUsageRecord is null || x.AuthoritativeTotal < 0m) ||
            unacceptedItems.Select(x => x.ActualRecord).Distinct().Count() != unacceptedItems.Length ||
            wallClockObservedAtUtc.HasValue != financialTimeWatermarkUtc.HasValue ||
            (wallClockObservedAtUtc.HasValue && financialTimeWatermarkUtc.HasValue &&
                (wallClockObservedAtUtc.Value == default || financialTimeWatermarkUtc.Value == default ||
                 wallClockObservedAtUtc.Value.ToUniversalTime() > financialTimeWatermarkUtc.Value.ToUniversalTime())))
            throw new ArgumentException("Reservation lifecycle, exposure, or incident evidence is inconsistent.");
        var dispatchRequired = status is BudgetReservationStatus.Dispatched or BudgetReservationStatus.Unresolved or BudgetReservationStatus.Settled;
        if (dispatchRequired != dispatchAuthorizedAtUtc.HasValue ||
            (dispatchAuthorizedAtUtc.HasValue && (dispatchAuthorizedAtUtc.Value == default ||
                dispatchAuthorizedAtUtc.Value.ToUniversalTime() < correlation.AdmittedAtUtc.ToUniversalTime() ||
                consumption is null || consumption.IssuedAtUtc.ToUniversalTime() > consumption.ConsumedAtUtc.ToUniversalTime() ||
                consumption.ConsumedAtUtc.ToUniversalTime() < correlation.AdmittedAtUtc.ToUniversalTime() ||
                consumption.ConsumedAtUtc.ToUniversalTime() > dispatchAuthorizedAtUtc.Value.ToUniversalTime() ||
                dispatchAuthorizedAtUtc.Value.ToUniversalTime() >= consumption.ExpiresAtUtc.ToUniversalTime() ||
                (financialTimeWatermarkUtc.HasValue && dispatchAuthorizedAtUtc.Value.ToUniversalTime() > financialTimeWatermarkUtc.Value.ToUniversalTime()))))
            throw new ArgumentException("Committed dispatch evidence contradicts reservation lifecycle or authorization chronology.");
        if (conflictItems.Any(x =>
            x.OriginalCandidateEvidence is not null &&
                (x.OriginalCandidateEvidence.RequestId != correlation.RequestId ||
                 x.OriginalCandidateEvidence.ReservationId != reservationId ||
                 x.ConflictingActualRecord?.IsFinanciallyEquivalentTo(x.OriginalCandidateEvidence.ActualRecord) != true) ||
            x.QualifyingEvidence is not null &&
                (x.QualifyingEvidence.RequestId != correlation.RequestId ||
                 x.QualifyingEvidence.ReservationId != reservationId ||
                 x.ConflictingActualRecord?.IsFinanciallyEquivalentTo(x.QualifyingEvidence.ActualRecord) != true) ||
            (x.QualificationEstablishedAtUtc.HasValue &&
                (x.QualificationEstablishedAtUtc.Value == default || x.QualifyingEvidence is null))))
            throw new ArgumentException("Conflict qualification evidence is inconsistent.");
        ReservationId = reservationId;
        Correlation = correlation;
        OriginalPeriod = originalPeriod;
        ExposureEvaluationPeriod = exposureEvaluationPeriod;
        BudgetPolicy = budgetPolicy;
        MonetaryBound = monetaryBound;
        Status = status;
        AuthorizationConsumption = consumption;
        Observations = Array.AsReadOnly(observationItems);
        AcceptedActual = acceptedActual;
        CurrentOutstanding = currentOutstanding;
        PriorPeriodCarry = priorPeriodCarry;
        DisputeExposure = disputeExposure;
        Conflicts = Array.AsReadOnly(conflictItems);
        Incidents = Array.AsReadOnly(incidentItems);
        Resolutions = Array.AsReadOnly(resolutionItems);
        UnacceptedSettlementEvidence = Array.AsReadOnly(unacceptedItems);
        WallClockObservedAtUtc = wallClockObservedAtUtc?.ToUniversalTime();
        FinancialTimeWatermarkUtc = financialTimeWatermarkUtc?.ToUniversalTime();
        DispatchAuthorizedAtUtc = dispatchAuthorizedAtUtc?.ToUniversalTime();
    }
    public Guid ReservationId { get; }
    public PreDispatchCorrelation Correlation { get; }
    public BudgetPeriod OriginalPeriod { get; }
    public BudgetPeriod ExposureEvaluationPeriod { get; }
    public BudgetPolicyApprovalProvenance BudgetPolicy { get; }
    public MonetaryBoundProvenance MonetaryBound { get; }
    public BudgetReservationStatus Status { get; }
    public AuthorizationConsumptionEvidence? AuthorizationConsumption { get; }
    public IReadOnlyList<ProviderDispatchObservation> Observations { get; }
    public BudgetSettlementEvidence? AcceptedActual { get; }
    public decimal CurrentOutstanding { get; }
    public decimal PriorPeriodCarry { get; }
    public decimal DisputeExposure { get; }
    public IReadOnlyList<SettlementConflictEvidence> Conflicts { get; }
    public IReadOnlyList<BudgetFinancialIncident> Incidents { get; }
    public IReadOnlyList<IncidentResolutionEvidence> Resolutions { get; }
    public IReadOnlyList<BudgetSettlementEvidence> UnacceptedSettlementEvidence { get; }
    public DateTimeOffset? WallClockObservedAtUtc { get; }
    public DateTimeOffset? FinancialTimeWatermarkUtc { get; }
    public DateTimeOffset? DispatchAuthorizedAtUtc { get; }
}

public enum BudgetAuditEventKind
{
    PreReservationRejected = 1, ReservationApproved = 2, AuthorizationConsumed = 3,
    AuthorizationConsumptionRejected = 4, DispatchAuthorized = 5, DispatchRejected = 6,
    ConfirmedPreDispatchRelease = 7, UnresolvedExposure = 8, ActualSettlement = 9,
    DuplicateOperation = 10, SettlementConflict = 11, FinancialIncident = 12,
    SpendingSuspended = 13, IncidentResolved = 14, OperationRejected = 15
}
public sealed record BudgetAuditEvent(Guid EventId, BudgetAuditEventKind Kind, Guid RequestId,
    Guid? ReservationId, Guid? ExecutionId, Guid? AssignmentId, string? OrganizationId,
    string? EmployeeId, string? RegisteredAgentKey, string? Provider, string? RequestedModel,
    string? RequestedProcessingTier, string? Currency, BudgetPeriod? OriginalPeriod,
    Guid? BudgetPolicyId, string? BudgetApprovalReference, Guid? MonetaryBoundPolicyId,
    string? MonetaryBoundApprovalReference, decimal? ReservedAmount, decimal? SettledAmount,
    decimal? DisputeExposure, Guid? IncidentId, BudgetReservationStatus? PreviousState,
    BudgetReservationStatus? ResultingState, DateTimeOffset OccurredAtUtc,
    string ReasonOrDisposition, string? EvidenceReference)
{
    public void EnsureValid()
    {
        if (EventId == Guid.Empty || RequestId == Guid.Empty || !Enum.IsDefined(Kind) || OccurredAtUtc == default ||
            string.IsNullOrWhiteSpace(ReasonOrDisposition))
            throw new InvalidOperationException("Invalid audit event.");
        OriginalPeriod?.EnsureValid();
        if (ReservationId == Guid.Empty || BudgetPolicyId == Guid.Empty || MonetaryBoundPolicyId == Guid.Empty || IncidentId == Guid.Empty)
            throw new InvalidOperationException("Absent audit identities must be null, not empty GUIDs.");
        var preReservation = Kind == BudgetAuditEventKind.PreReservationRejected;
        var uncorrelatedRejection = Kind == BudgetAuditEventKind.OperationRejected && ReservationId is null;
        if (!preReservation && !uncorrelatedRejection && (ReservationId is null || OriginalPeriod is null || !StringComparer.Ordinal.Equals(Currency, "USD") ||
            string.IsNullOrWhiteSpace(OrganizationId) || string.IsNullOrWhiteSpace(EmployeeId) ||
            string.IsNullOrWhiteSpace(RegisteredAgentKey) || string.IsNullOrWhiteSpace(Provider) ||
            string.IsNullOrWhiteSpace(RequestedModel) || string.IsNullOrWhiteSpace(RequestedProcessingTier) ||
            BudgetPolicyId is null || string.IsNullOrWhiteSpace(BudgetApprovalReference) ||
            MonetaryBoundPolicyId is null || string.IsNullOrWhiteSpace(MonetaryBoundApprovalReference) || ReservedAmount is null))
            throw new InvalidOperationException("Lifecycle event requires original scope, USD period, both policy provenances, and reserved amount.");
        if (preReservation && ReservationId is not null)
            throw new InvalidOperationException("Pre-reservation rejection cannot invent a reservation identity.");

        switch (Kind)
        {
            case BudgetAuditEventKind.ReservationApproved:
                Require(PreviousState is null && ResultingState == BudgetReservationStatus.Reserved, "Invalid initial reservation state.");
                break;
            case BudgetAuditEventKind.AuthorizationConsumed:
                Require(PreviousState == BudgetReservationStatus.Reserved && ResultingState == BudgetReservationStatus.Reserved &&
                    !string.IsNullOrWhiteSpace(EvidenceReference), "Consumption event requires unchanged reserved state and evidence.");
                break;
            case BudgetAuditEventKind.AuthorizationConsumptionRejected:
                Require(PreviousState.HasValue && Enum.IsDefined(PreviousState.Value) && ResultingState == PreviousState &&
                    !string.IsNullOrWhiteSpace(EvidenceReference), "Rejected consumption must preserve the actual lifecycle state.");
                break;
            case BudgetAuditEventKind.DispatchAuthorized:
                Require(PreviousState == BudgetReservationStatus.Reserved && ResultingState == BudgetReservationStatus.Dispatched &&
                    !string.IsNullOrWhiteSpace(EvidenceReference), "Dispatch authorization requires the first transition evidence.");
                break;
            case BudgetAuditEventKind.DispatchRejected:
                Require(PreviousState.HasValue && Enum.IsDefined(PreviousState.Value) && ResultingState == PreviousState &&
                    !string.IsNullOrWhiteSpace(EvidenceReference), "Rejected dispatch must preserve the actual lifecycle state.");
                break;
            case BudgetAuditEventKind.ConfirmedPreDispatchRelease:
                Require(PreviousState == BudgetReservationStatus.Reserved && ResultingState == BudgetReservationStatus.Released &&
                    !string.IsNullOrWhiteSpace(EvidenceReference), "Release requires confirmed no-dispatch evidence.");
                break;
            case BudgetAuditEventKind.UnresolvedExposure:
                Require(ResultingState == BudgetReservationStatus.Unresolved && ReservedAmount is not null &&
                    !string.IsNullOrWhiteSpace(EvidenceReference), "Unresolved exposure requires retained-bound evidence.");
                break;
            case BudgetAuditEventKind.ActualSettlement:
                Require(SettledAmount is not null && ResultingState == BudgetReservationStatus.Settled &&
                    !string.IsNullOrWhiteSpace(EvidenceReference), "Settlement requires accepted actual evidence.");
                break;
            case BudgetAuditEventKind.SettlementConflict:
                Require(PreviousState.HasValue && ResultingState == PreviousState && IncidentId is not null &&
                    DisputeExposure is not null && !string.IsNullOrWhiteSpace(EvidenceReference),
                    "Conflict evidence must preserve lifecycle state and identify dispute protection.");
                break;
            case BudgetAuditEventKind.FinancialIncident:
            case BudgetAuditEventKind.SpendingSuspended:
                Require(PreviousState.HasValue && ResultingState == PreviousState && IncidentId is not null &&
                    !string.IsNullOrWhiteSpace(EvidenceReference), "Incident evidence must preserve lifecycle state.");
                break;
            case BudgetAuditEventKind.IncidentResolved:
                Require(PreviousState.HasValue && ResultingState == PreviousState && IncidentId is not null &&
                    !string.IsNullOrWhiteSpace(BudgetApprovalReference) && !string.IsNullOrWhiteSpace(EvidenceReference),
                    "Resolution requires unchanged lifecycle state, approval, and evidence.");
                break;
            case BudgetAuditEventKind.PreReservationRejected:
                Require(ReservationId is null && PreviousState is null && ResultingState is null, "Pre-reservation rejection has no reservation state.");
                break;
            case BudgetAuditEventKind.DuplicateOperation:
                Require(PreviousState.HasValue && Enum.IsDefined(PreviousState.Value) && ResultingState == PreviousState &&
                    !string.IsNullOrWhiteSpace(EvidenceReference),
                    "Duplicate operation must preserve lifecycle state and identify the original operation.");
                break;
            case BudgetAuditEventKind.OperationRejected:
                Require(uncorrelatedRejection
                    ? PreviousState is null && ResultingState is null && !string.IsNullOrWhiteSpace(EvidenceReference)
                    : PreviousState.HasValue && Enum.IsDefined(PreviousState.Value) && ResultingState == PreviousState &&
                      !string.IsNullOrWhiteSpace(EvidenceReference),
                    "Rejected operation must be uncorrelated or preserve the actual lifecycle state.");
                break;
            default:
                throw new InvalidOperationException("Unsupported audit event kind.");
        }
        if (ReservedAmount < 0m || SettledAmount < 0m || DisputeExposure < 0m)
            throw new InvalidOperationException("Negative audit amount.");

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}

public sealed class BudgetAccountSnapshot
{
    public BudgetAccountSnapshot(string organizationId, string employeeId, BudgetPeriod period, string currency,
        decimal organizationLimit, FinancialExposureComponents organizationExposure, bool organizationSuspended,
        decimal employeeLimit, FinancialExposureComponents employeeExposure, bool employeeSuspended,
        IEnumerable<BudgetReservationSnapshot> reservations, IEnumerable<SettlementConflictEvidence> disputes,
        IEnumerable<BudgetFinancialIncident> incidents, IEnumerable<BudgetAuditEvent> audit,
        IEnumerable<IncidentResolutionEvidence> incidentResolutions,
        DateTimeOffset? wallClockObservedAtUtc = null, DateTimeOffset? financialTimeWatermarkUtc = null,
        bool failClosed = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(organizationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(employeeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(currency);
        period.EnsureValid();
        if (!StringComparer.Ordinal.Equals(currency, "USD")) throw new ArgumentException("Budget snapshots use USD.", nameof(currency));
        ArgumentNullException.ThrowIfNull(organizationExposure);
        ArgumentNullException.ThrowIfNull(employeeExposure);
        ArgumentNullException.ThrowIfNull(reservations);
        ArgumentNullException.ThrowIfNull(disputes);
        ArgumentNullException.ThrowIfNull(incidents);
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(incidentResolutions);
        if (organizationLimit < 0m || employeeLimit < 0m) throw new ArgumentOutOfRangeException(nameof(organizationLimit));
        var reservationItems = reservations.ToArray();
        var disputeItems = disputes.ToArray();
        var incidentItems = incidents.ToArray();
        var auditItems = audit.ToArray();
        var resolutionItems = incidentResolutions.ToArray();
        if (reservationItems.Any(x => x.ExposureEvaluationPeriod != period ||
                x.Correlation.OrganizationId != organizationId || x.Correlation.EmployeeId != employeeId) ||
            disputeItems.Any(x => x.RequestId == Guid.Empty || x.ReservationId == Guid.Empty) ||
            incidentItems.Any(x => x.IncidentId == Guid.Empty) || auditItems.Any(x => x.RequestId == Guid.Empty) ||
            resolutionItems.Any(x => x.IncidentId == Guid.Empty))
            throw new ArgumentException("Account snapshot contains evidence outside its declared accounting context.");
        if (wallClockObservedAtUtc.HasValue != financialTimeWatermarkUtc.HasValue ||
            (wallClockObservedAtUtc.HasValue && financialTimeWatermarkUtc.HasValue &&
                (wallClockObservedAtUtc.Value == default || financialTimeWatermarkUtc.Value == default ||
                 wallClockObservedAtUtc.Value.ToUniversalTime() > financialTimeWatermarkUtc.Value.ToUniversalTime())))
            throw new ArgumentException("Trusted clock evidence is inconsistent.");
        OrganizationId = organizationId;
        EmployeeId = employeeId;
        Period = period;
        Currency = currency;
        OrganizationLimit = organizationLimit;
        OrganizationExposure = organizationExposure;
        OrganizationAvailable = organizationExposure.Available(organizationLimit);
        OrganizationSuspended = organizationSuspended;
        EmployeeLimit = employeeLimit;
        EmployeeExposure = employeeExposure;
        EmployeeAvailable = employeeExposure.Available(employeeLimit);
        EmployeeSuspended = employeeSuspended;
        Reservations = Array.AsReadOnly(reservationItems);
        Disputes = Array.AsReadOnly(disputeItems);
        Incidents = Array.AsReadOnly(incidentItems);
        Audit = Array.AsReadOnly(auditItems);
        IncidentResolutions = Array.AsReadOnly(resolutionItems);
        WallClockObservedAtUtc = wallClockObservedAtUtc?.ToUniversalTime();
        FinancialTimeWatermarkUtc = financialTimeWatermarkUtc?.ToUniversalTime();
        FailClosed = failClosed;
    }

    public string OrganizationId { get; }
    public string EmployeeId { get; }
    public BudgetPeriod Period { get; }
    public string Currency { get; }
    public decimal OrganizationLimit { get; }
    public FinancialExposureComponents OrganizationExposure { get; }
    public decimal OrganizationAvailable { get; }
    public bool OrganizationSuspended { get; }
    public decimal EmployeeLimit { get; }
    public FinancialExposureComponents EmployeeExposure { get; }
    public decimal EmployeeAvailable { get; }
    public bool EmployeeSuspended { get; }
    public IReadOnlyList<BudgetReservationSnapshot> Reservations { get; }
    public IReadOnlyList<SettlementConflictEvidence> Disputes { get; }
    public IReadOnlyList<BudgetFinancialIncident> Incidents { get; }
    public IReadOnlyList<BudgetAuditEvent> Audit { get; }
    public IReadOnlyList<IncidentResolutionEvidence> IncidentResolutions { get; }
    public DateTimeOffset? WallClockObservedAtUtc { get; }
    public DateTimeOffset? FinancialTimeWatermarkUtc { get; }
    public bool FailClosed { get; }
}
