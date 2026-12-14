# Proposed budget contract specification

**Status:** proposed design, not implemented. The original contract draft below is historical; where it conflicts with the **R1 authoritative contract corrections** at the end of this document, the R1 section supersedes it. R1 corrections are not production APIs. No external API or package is introduced. Use the repository target `net10.0`, nullable enabled, BCL collections/time/numerics, and existing financial contracts.

## Proposed file footprint and ownership

| Proposed file/type | Project | Responsibility / consumers | Why new; dependencies |
|---|---|---|---|
| `Financial/BudgetPeriod.cs` — `BudgetPeriod` | Contracts | Valid UTC calendar-month key for all policy, reservation and account values. | Existing pricing timestamps are not budget periods; pure BCL value object. |
| `Financial/EmployeeBudgetAllocation.cs` — `EmployeeBudgetAllocation` | Contracts | Explicit employee cap for one policy period. | No existing allocation contract. |
| `Financial/BudgetIdentityMapping.cs` — `BudgetIdentityMapping` | Contracts | Immutable exact agent-key to employee-budget-identity mapping for one configured organization. | No trusted mapping contract exists; keep the mapping separate from amounts and load it only from host configuration. |
| `Financial/BudgetPolicy.cs` — `BudgetPolicy` | Contracts | Immutable one-organization USD cap, employee allocations, approval/effective metadata. | Existing `ProviderRequestPolicy` is provider security, not financial budget; existing monetary bound policy prices a request, not spending allocation. |
| `Financial/BudgetReservationStatus.cs` — enum | Contracts | Lifecycle states below. | No reservation state exists. |
| `Financial/BudgetReservation.cs` — `BudgetReservation`, `BudgetReservationHandle`, `BudgetReservationRequest` | Contracts | Immutable request-specific hold, attribution, bound provenance and opaque owner capability. | Financial record is post-call evidence; request ID alone is insufficient ownership. |
| `Financial/BudgetReservationResult.cs` — result and dispositions | Contracts | Explicit created/rejected/conflict result, without leaking a reusable handle for duplicates. | No existing budget outcome. |
| `Financial/BudgetSettlementResult.cs` — settlement outcome | Contracts | Settled/known-zero/unresolved/incident/duplicate/conflict results. | Existing `UsageCostRecord` is not budget mutation authority. |
| `Financial/BudgetAccountSnapshot.cs` — immutable snapshot and audit event | Contracts | Read-only account/reservation/audit evidence. | Existing financial recorder snapshot has different purpose and no atomic budget invariant. |
| `Interfaces/Financial/IBudgetReservationStore.cs` | Application | Synchronous atomic commands/snapshots; implemented only by Infrastructure. | Process-local budget authority needs an explicit port. |
| `Interfaces/Financial/IBudgetReservationService.cs` | Application | Gate-facing orchestration of identity, policy, bound, owner, auth and store sequence. | Combines established authorities without adding a second monetary engine. |
| `Interfaces/Financial/IRequestCostBoundPolicyResolver.cs` | Application | Resolve exactly one trusted approved policy, with separately verified coverage provenance. | Current bound policy is caller data and no runtime resolver is registered. |
| `Services/Financial/BudgetReservationService.cs` | Application | Resolves identities from immutable `BudgetIdentityMapping`; calls existing `IRequestCostBoundCalculator`, actual calculator at settlement boundary, policy resolver and store. | Encodes trusted orchestration; do not put domain decisions in WebAPI or Infrastructure. |
| `Financial/InMemoryBudgetReservationStore.cs` | Infrastructure | One singleton lock/state instance; all accounting transitions and audit evidence. | Existing recorder is not an account ledger. No persistence package. |
| `Configuration/BudgetPolicyConfiguration.cs`, `RequestCostBoundPolicyConfiguration.cs` | WebAPI | Strict parse/validate at startup; immutable approved snapshots. | Configuration parsing belongs in composition; never accept values from request body. |

No separate balance entity, repository abstraction, generic transaction framework, durable database, second calculator, pricing catalog fork, or budget middleware is justified. Use existing `BudgetPeriod`, `RequestCostBoundPolicy`, `IRequestCostBoundCalculator`, `IActualUsageCostCalculator`, `TokenUsageRecord`, `UsageCostRecord`, `IUsageRecorder`, `ProviderRequestAuthorizationContext`, and `TimeProvider` where they already satisfy their distinct roles.

## Historical first-pass contracts — superseded where R1 differs

**Do not implement this first-pass code block as written.** Its `BudgetPeriod`, generic dispatch result, handle-based settlement methods, and duplicated monetary-policy metadata are superseded by the R1 authoritative contract corrections at the end of this file. It is retained only to preserve the original design record.

**Contracts project — `Organization.Contracts.Financial`**

Patterns: Immutable Value Object, Defensive Copy, Domain Value Object.

```csharp
using System.Collections.ObjectModel;

namespace Organization.Contracts.Financial;

public readonly record struct BudgetPeriod
{
    public BudgetPeriod(int year, int month)
    {
        if (year is < 1 or > 9999) throw new ArgumentOutOfRangeException(nameof(year));
        if (month is < 1 or > 12) throw new ArgumentOutOfRangeException(nameof(month));
        Year = year;
        Month = month;
    }

    public int Year { get; }
    public int Month { get; }
    public DateTimeOffset StartUtc => new(Year, Month, 1, 0, 0, 0, TimeSpan.Zero);
    public DateTimeOffset EndUtc => StartUtc.AddMonths(1);

    public static BudgetPeriod FromUtc(DateTimeOffset instant)
    {
        if (instant == default) throw new ArgumentOutOfRangeException(nameof(instant));
        var utc = instant.ToUniversalTime();
        return new BudgetPeriod(utc.Year, utc.Month);
    }
}

public sealed record EmployeeBudgetAllocation(string EmployeeId, decimal Limit);

public sealed class BudgetIdentityMapping
{
    public BudgetIdentityMapping(string organizationId,
        IEnumerable<KeyValuePair<string, string>> agentToEmployee)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(organizationId);
        ArgumentNullException.ThrowIfNull(agentToEmployee);
        var entries = agentToEmployee.ToArray();
        if (entries.Length == 0 || entries.Any(x =>
                string.IsNullOrWhiteSpace(x.Key) || string.IsNullOrWhiteSpace(x.Value)) ||
            entries.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count() != entries.Length)
            throw new ArgumentException("Trusted identity mapping is missing or ambiguous.", nameof(agentToEmployee));
        OrganizationId = organizationId;
        AgentToEmployee = new ReadOnlyDictionary<string, string>(
            entries.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal));
    }

    public string OrganizationId { get; }
    public IReadOnlyDictionary<string, string> AgentToEmployee { get; }

    public bool TryResolveEmployeeId(string registeredAgentKey, out string employeeId) =>
        AgentToEmployee.TryGetValue(registeredAgentKey, out employeeId!);
}

public sealed class BudgetPolicy
{
    public BudgetPolicy(Guid policyId, string organizationId, BudgetPeriod period,
        string currency, decimal organizationLimit,
        IEnumerable<EmployeeBudgetAllocation> allocations,
        string approvalReference, DateTimeOffset effectiveFrom,
        DateTimeOffset expiresAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(organizationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(currency);
        ArgumentException.ThrowIfNullOrWhiteSpace(approvalReference);
        ArgumentNullException.ThrowIfNull(allocations);
        if (policyId == Guid.Empty || currency != "USD" || organizationLimit < 0m ||
            period.Year is < 1 or > 9999 || period.Month is < 1 or > 12 ||
            effectiveFrom == default || expiresAt <= effectiveFrom)
            throw new ArgumentException("Invalid budget policy.");

        var copy = allocations.ToArray();
        if (copy.Length == 0 || copy.Any(x => x is null ||
                string.IsNullOrWhiteSpace(x.EmployeeId) || x.Limit < 0m) ||
            copy.Select(x => x.EmployeeId).Distinct(StringComparer.Ordinal).Count() != copy.Length)
            throw new ArgumentException("Employee allocations are missing or invalid.", nameof(allocations));

        decimal allocationTotal = 0m;
        try
        {
            checked
            {
                foreach (var allocation in copy) allocationTotal += allocation.Limit;
            }
        }
        catch (OverflowException exception)
        {
            throw new ArgumentException("Employee allocation total overflowed.", nameof(allocations), exception);
        }
        if (allocationTotal > organizationLimit)
            throw new ArgumentException("Employee allocations exceed organization policy.", nameof(allocations));

        PolicyId = policyId;
        OrganizationId = organizationId;
        Period = period;
        Currency = currency;
        OrganizationLimit = organizationLimit;
        Allocations = new ReadOnlyDictionary<string, decimal>(
            copy.ToDictionary(x => x.EmployeeId, x => x.Limit, StringComparer.Ordinal));
        ApprovalReference = approvalReference;
        EffectiveFrom = effectiveFrom.ToUniversalTime();
        ExpiresAt = expiresAt.ToUniversalTime();
    }

    public Guid PolicyId { get; }
    public string OrganizationId { get; }
    public BudgetPeriod Period { get; }
    public string Currency { get; }
    public decimal OrganizationLimit { get; }
    public IReadOnlyDictionary<string, decimal> Allocations { get; }
    public string ApprovalReference { get; }
    public DateTimeOffset EffectiveFrom { get; }
    public DateTimeOffset ExpiresAt { get; }
}

public enum BudgetReservationStatus
{
    Reserved = 1, Dispatched = 2, Settled = 3, Released = 4, Unresolved = 5
}

public enum BudgetAuthorizationOutcome { Consumed = 1, ConsumptionFailed = 2 }

public readonly record struct BudgetReservationHandle(
    Guid ReservationId, Guid OwnerToken, Guid RequestId);

public sealed record BudgetReservationRequest(Guid RequestId, Guid? ExecutionId,
    Guid? AssignmentId, string OrganizationId, string EmployeeId, string Provider,
    string Model, string ProcessingTier, string Currency, BudgetPeriod Period,
    decimal BoundAmount, Guid BoundPolicyId, string BoundApprovalReference,
    DateTimeOffset CreatedAtUtc);

public sealed record BudgetReservation(Guid ReservationId, Guid RequestId,
    Guid? ExecutionId, Guid? AssignmentId, string OrganizationId, string EmployeeId,
    string Provider, string Model, string ProcessingTier, string Currency,
    BudgetPeriod Period, decimal BoundAmount, Guid BoundPolicyId,
    string BoundApprovalReference, BudgetReservationStatus Status,
    DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc,
    decimal? SettledAmount, UsageCostRecord? AcceptedActualRecord,
    string? IncidentReference, string? SettlementEvidenceReference);

public enum BudgetReservationDisposition
{
    Created = 1, Rejected = 2, DuplicateRequest = 3, Conflict = 4
}

public sealed record BudgetReservationResult(BudgetReservationDisposition Disposition,
    BudgetReservationHandle? Handle, BudgetReservation? Reservation, string Reason);

public enum BudgetSettlementDisposition
{
    Settled = 1, KnownZero = 2, Unresolved = 3, OverBoundIncident = 4,
    IdenticalDuplicate = 5, ConflictingEvidence = 6, Rejected = 7
}

public sealed record BudgetSettlementResult(BudgetSettlementDisposition Disposition,
    BudgetReservation? Reservation, decimal? ActualAmount, string? IncidentId, string Reason);

public sealed class BudgetAccountSnapshot
{
    public BudgetAccountSnapshot(string organizationId, string employeeId,
        BudgetPeriod period, string currency,
        decimal organizationLimit, decimal organizationSettled,
        decimal organizationReserved, decimal organizationAvailable,
        bool organizationSuspended, decimal employeeLimit,
        decimal employeeSettled, decimal employeeReserved,
        decimal employeeAvailable, bool employeeSuspended,
        IEnumerable<BudgetReservation> reservations, IEnumerable<BudgetAuditEvent> audit)
    {
        ArgumentNullException.ThrowIfNull(reservations);
        ArgumentNullException.ThrowIfNull(audit);
        OrganizationId = organizationId; EmployeeId = employeeId; Period = period;
        Currency = currency; OrganizationLimit = organizationLimit;
        OrganizationSettled = organizationSettled; OrganizationReserved = organizationReserved;
        OrganizationAvailable = organizationAvailable; OrganizationSuspended = organizationSuspended;
        EmployeeLimit = employeeLimit; EmployeeSettled = employeeSettled;
        EmployeeReserved = employeeReserved; EmployeeAvailable = employeeAvailable;
        EmployeeSuspended = employeeSuspended;
        Reservations = Array.AsReadOnly(reservations.ToArray());
        Audit = Array.AsReadOnly(audit.ToArray());
    }

    public string OrganizationId { get; }
    public string EmployeeId { get; }
    public BudgetPeriod Period { get; }
    public string Currency { get; }
    public decimal OrganizationLimit { get; }
    public decimal OrganizationSettled { get; }
    public decimal OrganizationReserved { get; }
    public decimal OrganizationAvailable { get; }
    public bool OrganizationSuspended { get; }
    public decimal EmployeeLimit { get; }
    public decimal EmployeeSettled { get; }
    public decimal EmployeeReserved { get; }
    public decimal EmployeeAvailable { get; }
    public bool EmployeeSuspended { get; }
    public IReadOnlyList<BudgetReservation> Reservations { get; }
    public IReadOnlyList<BudgetAuditEvent> Audit { get; }
}

public sealed record BudgetAuditEvent(Guid EventId, string Kind, string Actor,
    Guid RequestId, Guid ReservationId, Guid? ExecutionId, Guid? AssignmentId,
    string OrganizationId, string EmployeeId, string Provider, string Model,
    string ProcessingTier, string Currency, BudgetPeriod Period, Guid? BoundPolicyId,
    string? BoundPolicyApprovalReference, decimal? ReservedAmount,
    decimal? SettledAmount, BudgetReservationStatus? PreviousState,
    BudgetReservationStatus? ResultingState, DateTimeOffset OccurredAtUtc,
    string? EvidenceReference, string Reason);
```

**Application project — `Organization.Application.Interfaces.Financial`**

Patterns: Ports and Adapters, Policy Resolver, Capability Handle, Atomic Unit of Work.

```csharp
using System.Collections.Frozen;
using Organization.Contracts.Financial;
using Organization.Contracts.Security;

namespace Organization.Application.Interfaces.Financial;

public interface IRequestCostBoundPolicyResolver
{
    TrustedRequestCostBoundPolicy Resolve(RequestCostBoundPolicyQuery query);
}

public interface IBudgetReservationStore
{
    BudgetReservationResult TryReserve(BudgetReservationRequest request);
    BudgetReservationResult MarkDispatched(BudgetReservationHandle handle, DateTimeOffset markedAtUtc);
    BudgetReservationResult ReleaseBeforeDispatch(BudgetReservationHandle handle,
        DateTimeOffset releasedAtUtc, string evidenceReference);
    void RecordAuthorizationOutcome(BudgetReservationHandle handle,
        BudgetAuthorizationOutcome outcome, DateTimeOffset occurredAtUtc, string reason);
    BudgetSettlementResult MarkUnresolved(BudgetReservationHandle handle,
        DateTimeOffset markedAtUtc, string reason);
    BudgetSettlementResult Settle(BudgetReservationHandle handle,
        AuthoritativeActualSettlement settlement, DateTimeOffset settledAtUtc);
    BudgetAccountSnapshot GetSnapshot(string organizationId, string employeeId, BudgetPeriod period);
}

public interface IBudgetReservationService
{
    BudgetReservationResult Reserve(ProviderRequestAuthorization authorization,
        InputTokenBound inputBound, UsageExecutionContextSnapshot execution);
    void RecordAuthorizationOutcome(BudgetReservationHandle handle,
        BudgetAuthorizationOutcome outcome, string reason);
    BudgetReservationResult MarkDispatched(BudgetReservationHandle handle);
    BudgetReservationResult ReleaseConfirmedNoDispatch(BudgetReservationHandle handle,
        string evidenceReference);
    BudgetSettlementResult SettleRecordedUsage(BudgetReservationHandle handle, Guid requestId);
    BudgetSettlementResult PreserveUnresolved(BudgetReservationHandle handle, string reason);
}

public enum BillableCostDimension
{
    Endpoint = 1, Region = 2, ProcessingTier = 3, OrdinaryInput = 4,
    CachedInput = 5, CacheWriteAndRetention = 6, OutputAndReasoning = 7,
    ModalityAndRendering = 8, ToolAndAttemptFees = 9, RetryAndAttemptCount = 10,
    BackgroundOrContinuation = 11, AccountPremiumAndTax = 12, CurrencyAndRates = 13
}

public sealed record RequestCostBoundPolicyQuery(string Provider, string Model,
    string RequestedProcessingTier, string Currency, DateTimeOffset RequestedAtUtc);

public sealed class TrustedRequestCostBoundPolicy
{
    public TrustedRequestCostBoundPolicy(RequestCostBoundPolicy calculationPolicy,
        string approvalReference, string approver, DateTimeOffset effectiveFrom,
        DateTimeOffset expiresAt, IEnumerable<BillableCostDimension> verifiedBillableDimensions,
        string evidenceReference)
    {
        ArgumentNullException.ThrowIfNull(calculationPolicy);
        ArgumentNullException.ThrowIfNull(verifiedBillableDimensions);
        ArgumentException.ThrowIfNullOrWhiteSpace(approvalReference);
        ArgumentException.ThrowIfNullOrWhiteSpace(approver);
        ArgumentException.ThrowIfNullOrWhiteSpace(evidenceReference);
        if (effectiveFrom == default || expiresAt <= effectiveFrom)
            throw new ArgumentException("Invalid trusted policy period.");
        var dimensions = verifiedBillableDimensions.ToArray();
        if (dimensions.Any(x => !Enum.IsDefined(x)) ||
            Enum.GetValues<BillableCostDimension>().Except(dimensions).Any())
            throw new ArgumentException("Billable coverage is incomplete or invalid.", nameof(verifiedBillableDimensions));
        CalculationPolicy = calculationPolicy;
        ApprovalReference = approvalReference;
        Approver = approver;
        EffectiveFrom = effectiveFrom.ToUniversalTime();
        ExpiresAt = expiresAt.ToUniversalTime();
        VerifiedBillableDimensions = dimensions.ToFrozenSet();
        EvidenceReference = evidenceReference;
    }

    public RequestCostBoundPolicy CalculationPolicy { get; }
    public string ApprovalReference { get; }
    public string Approver { get; }
    public DateTimeOffset EffectiveFrom { get; }
    public DateTimeOffset ExpiresAt { get; }
    public IReadOnlySet<BillableCostDimension> VerifiedBillableDimensions { get; }
    public string EvidenceReference { get; }
}

public sealed record UsageExecutionContextSnapshot(Guid? ExecutionId, Guid? AssignmentId);

public sealed record AuthoritativeActualSettlement(Guid RequestId, Guid? ExecutionId,
    Guid? AssignmentId, string OrganizationId, string EmployeeId,
    UsageCostRecord ActualRecord, string ProvenanceReference);
```

Validation is required at trusted boundaries: exact ordinal identity keys after one canonical normalization step, USD only, valid timestamps, non-empty request/reservation/policy IDs, positive bound, matching request/policy/authorization fields, approved limits and checked aggregate arithmetic. Configuration must reject invalid inputs before store use. `BudgetPolicy` defensively copies allocations and explicitly checks their sum; `BudgetAccountSnapshot` copies its nested collections; trusted policy freezes coverage evidence. On settlement, preserve the original bound and the full authoritative `UsageCostRecord`/pricing identity on the reservation; audit stores evidence reference and policy approval reference. Store snapshots must also return immutable reservation/audit objects, not live internal state.

These are proposed new APIs, not present in the repository. `IBudgetReservationStore` methods are synchronous so no network/async work occurs under its lock. The store creates the owner token itself and returns it only with the first successful reservation result; every later mutation checks owner token + reservation ID + request ID. `IBudgetReservationService` is the only composition-exposed entrypoint; `SettleRecordedUsage` loads exactly one original usage row by request ID and calculates it itself. Callers must never pass an arbitrary amount/record as authority. `AuthoritativeActualSettlement` is an application-to-store value; its DTO shape alone does not establish trust. The trusted service must build it only from a fresh `IActualUsageCostCalculator` result, validate every identity, and reject estimated/unknown/invalid statuses. No external HTTP or agent tool receives this object. The in-process store port is not a security boundary against malicious code in the same process; composition controls which trusted components receive it.

## Exception and mutability contract

Invalid caller/request shape: explicit argument/financial admission failure before state changes. Budget exhausted, missing policy/identity/unverified bounds: explicit rejected result or repository-standard provider rejection; never success-shaped default. Conflicting request/settlement: explicit conflict disposition, audit and preservation/suspension behavior from documents 06/08. Store arithmetic overflow/audit preparation failure: throw explicit operational exception and publish no financial mutation. On post-dispatch finalization failure, the prior Reserved/Dispatched exposure remains; don't cancel the hold. Snapshots are defensive, immutable copies. No store API may return a live dictionary or owner token to a different request.

The initial contracts above are **superseded where inconsistent with this R1 correction**. The correction below is the authoritative proposed design. Compilation in an isolated harness is design-syntax evidence only; it is not implementation or behavioral verification.

## R1 authoritative contract corrections

### Period and policy validity

`BudgetPeriod` remains a value type, but default must be invalid. Every trusted entry point calls `EnsureValid()`. `StartUtc` is the first instant of the UTC month. `EndExclusiveUtc` is nullable because year 9999 December has no representable next-month boundary; period membership compares the normalized UTC year/month, so no `AddMonths(1)` overflow is needed. Construction rejects year outside 1–9999 and month outside 1–12. `FromUtc` converts the input instant to UTC, then extracts UTC year/month. Equality is the validated year/month pair; default compares as invalid and is never admitted. The following is the complete proposed value object:

```csharp
public readonly record struct BudgetPeriod : IComparable<BudgetPeriod>
{
    private readonly bool _isValid;

    public BudgetPeriod(int year, int month)
    {
        if (year is < 1 or > 9999)
            throw new ArgumentOutOfRangeException(nameof(year));
        if (month is < 1 or > 12)
            throw new ArgumentOutOfRangeException(nameof(month));

        Year = year;
        Month = month;
        _isValid = true;
    }

    public int Year { get; }
    public int Month { get; }
    public bool IsValid => _isValid;

    public DateTimeOffset StartUtc
    {
        get
        {
            EnsureValid();
            return new DateTimeOffset(Year, Month, 1, 0, 0, 0, TimeSpan.Zero);
        }
    }

    public DateTimeOffset? EndExclusiveUtc
    {
        get
        {
            EnsureValid();
            if (Year == 9999 && Month == 12)
                return null;
            return Month == 12
                ? new DateTimeOffset(Year + 1, 1, 1, 0, 0, 0, TimeSpan.Zero)
                : new DateTimeOffset(Year, Month + 1, 1, 0, 0, 0, TimeSpan.Zero);
        }
    }

    public void EnsureValid()
    {
        if (!_isValid || Year is < 1 or > 9999 || Month is < 1 or > 12)
            throw new InvalidOperationException("The default or malformed budget period is invalid.");
    }

    public bool Contains(DateTimeOffset instant)
    {
        EnsureValid();
        var utc = instant.ToUniversalTime();
        return utc.Year == Year && utc.Month == Month;
    }

    public int CompareTo(BudgetPeriod other)
    {
        EnsureValid();
        other.EnsureValid();
        var yearComparison = Year.CompareTo(other.Year);
        return yearComparison != 0 ? yearComparison : Month.CompareTo(other.Month);
    }

    public static BudgetPeriod FromUtc(DateTimeOffset instant)
    {
        var utc = instant.ToUniversalTime();
        return new BudgetPeriod(utc.Year, utc.Month);
    }
}
```

Generated value equality includes the year/month and validity field. All valid instances compare by their year/month; default remains invalid and is rejected before use. `FromUtc` correctly accepts any representable `DateTimeOffset`, including its default minimum value, as an instant in January 0001 UTC.

Budget policy is immutable and period-specific. The host loads a finite approved policy set once at startup; duplicate policy IDs, duplicate `(organization, period)` policies, overlapping effective intervals, duplicate employee allocations, unknown/missing employees and normalization collisions fail startup. There is no auto-renewal or runtime mutation. `StructurallyValid`, `HostTrusted`, `ExplicitlyApproved`, `SyntheticOnly`, and `ProductionAuthorized` are distinct assertions: a configuration value cannot prove CEO approval by itself. For the prototype, host trust derives from a human-controlled reviewed configuration/change process with an approval identity/reference/timestamp and evidence locator; CEO identity is established by that process, not by accepting an arbitrary string. Actual allocation approval is absent; no spend-enabled defaults are allowed. Every initial policy is synthetic-only and not production-authorized. The immutable approval/provenance value must contain the following information; the host validator additionally proves it came from the reviewed human-controlled source:

```csharp
using System.Collections.Frozen;

public sealed record BudgetPolicyApprovalProvenance(
    Guid PolicyId,
    string OrganizationId,
    BudgetPeriod Period,
    string Currency,
    decimal OrganizationLimit,
    FrozenDictionary<string, decimal> EmployeeAllocations,
    string ApprovalAuthorityIdentity,
    DateTimeOffset ApprovedAtUtc,
    string ApprovalReference,
    DateTimeOffset EffectiveFromUtc,
    DateTimeOffset EffectiveUntilUtc,
    string TrustedConfigurationEvidenceReference,
    bool IsSynthetic,
    bool ProductionAuthorized);
```

This record’s shape alone does not establish approval. Structural validation rejects invalid values and copies allocations to a frozen collection; only the host’s reviewed change/configuration provenance can classify it HostTrusted/ExplicitlyApproved. Current policies remain synthetic and `ProductionAuthorized=false`.

The immutable policy collection accepts multiple explicitly approved periods and has no mutation/reload operation. This proposed constructor validates exact one-policy-per-organization-period, unique policy/approval identities, exact employee allocations, and period-bounded effective intervals. The trusted configuration loader separately verifies CEO approval provenance; structural validity is not approval.

```csharp
public sealed class ImmutableBudgetPolicyCollection
{
    private readonly FrozenDictionary<(string OrganizationId, BudgetPeriod Period),
        BudgetPolicyApprovalProvenance> _byPeriod;

    public ImmutableBudgetPolicyCollection(
        IEnumerable<BudgetPolicyApprovalProvenance> policies,
        IEnumerable<string> expectedEmployeeIds)
    {
        ArgumentNullException.ThrowIfNull(policies);
        ArgumentNullException.ThrowIfNull(expectedEmployeeIds);
        var expectedEmployees = expectedEmployeeIds.ToArray();
        if (expectedEmployees.Length == 0 ||
            expectedEmployees.Any(string.IsNullOrWhiteSpace) ||
            expectedEmployees.Distinct(StringComparer.Ordinal).Count() != expectedEmployees.Length)
            throw new ArgumentException("Employee identity set is missing or ambiguous.", nameof(expectedEmployeeIds));

        var expectedEmployeeSet = expectedEmployees.ToHashSet(StringComparer.Ordinal);
        var canonical = policies.Select(policy =>
        {
            var frozen = ValidateAndFreeze(policy);
            if (!frozen.EmployeeAllocations.Keys.ToHashSet(StringComparer.Ordinal)
                    .SetEquals(expectedEmployeeSet))
                throw new ArgumentException("Policy employee allocations do not match the trusted mapping.", nameof(policies));
            return frozen;
        }).ToArray();
        if (canonical.Length == 0 ||
            canonical.Select(x => x.PolicyId).Distinct().Count() != canonical.Length ||
            canonical.Select(x => x.ApprovalReference).Distinct(StringComparer.Ordinal).Count() != canonical.Length ||
            canonical.Select(x => (x.OrganizationId, x.Period)).Distinct().Count() != canonical.Length)
            throw new ArgumentException("Budget policy set contains duplicate identities or periods.", nameof(policies));

        _byPeriod = canonical.ToFrozenDictionary(
            x => (x.OrganizationId, x.Period), x => x);
    }

    public bool TryGetForAdmission(string organizationId, BudgetPeriod period,
        DateTimeOffset atUtc, out BudgetPolicyApprovalProvenance? policy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(organizationId);
        period.EnsureValid();
        var instant = atUtc.ToUniversalTime();
        if (!period.Contains(instant))
            throw new ArgumentException("Admission instant is outside the requested period.", nameof(atUtc));
        if (_byPeriod.TryGetValue((organizationId, period), out var candidate) &&
            instant >= candidate.EffectiveFromUtc && instant < candidate.EffectiveUntilUtc)
        {
            policy = candidate;
            return true;
        }
        policy = null;
        return false;
    }

    private static BudgetPolicyApprovalProvenance ValidateAndFreeze(
        BudgetPolicyApprovalProvenance policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentException.ThrowIfNullOrWhiteSpace(policy.OrganizationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(policy.Currency);
        ArgumentException.ThrowIfNullOrWhiteSpace(policy.ApprovalAuthorityIdentity);
        ArgumentException.ThrowIfNullOrWhiteSpace(policy.ApprovalReference);
        ArgumentException.ThrowIfNullOrWhiteSpace(policy.TrustedConfigurationEvidenceReference);
        ArgumentNullException.ThrowIfNull(policy.EmployeeAllocations);
        policy.Period.EnsureValid();
        if (policy.PolicyId == Guid.Empty || policy.Currency != "USD" ||
            policy.OrganizationLimit < 0m || policy.ApprovedAtUtc == default ||
            policy.EffectiveFromUtc == default || policy.EffectiveUntilUtc <= policy.EffectiveFromUtc ||
            !policy.Period.Contains(policy.EffectiveFromUtc) ||
            (policy.Period.EndExclusiveUtc is { } end && policy.EffectiveUntilUtc > end) ||
            (policy.IsSynthetic && policy.ProductionAuthorized))
            throw new ArgumentException("Budget policy provenance or period is invalid.", nameof(policy));

        decimal total = 0m;
        checked
        {
            foreach (var allocation in policy.EmployeeAllocations)
            {
                if (string.IsNullOrWhiteSpace(allocation.Key) || allocation.Value < 0m)
                    throw new ArgumentException("Employee allocation is invalid.", nameof(policy));
                total += allocation.Value;
            }
        }
        if (total > policy.OrganizationLimit)
            throw new ArgumentException("Employee allocations exceed the organization limit.", nameof(policy));

        return policy with
        {
            ApprovedAtUtc = policy.ApprovedAtUtc.ToUniversalTime(),
            EffectiveFromUtc = policy.EffectiveFromUtc.ToUniversalTime(),
            EffectiveUntilUtc = policy.EffectiveUntilUtc.ToUniversalTime(),
            EmployeeAllocations = policy.EmployeeAllocations.ToFrozenDictionary(StringComparer.Ordinal)
        };
    }
}
```

The policy-set constructor requires the keys of every period allocation to match `expectedEmployeeIds` exactly. The host loader also rejects unknown/missing agents and normalization collisions. For the initial four-agent set, the proposed mapping itself is one-to-one:

```csharp
public sealed class BudgetIdentityMapping
{
    public BudgetIdentityMapping(IEnumerable<KeyValuePair<string, string>> agentToEmployee,
        IEnumerable<string> registeredAgentKeys)
    {
        ArgumentNullException.ThrowIfNull(agentToEmployee);
        ArgumentNullException.ThrowIfNull(registeredAgentKeys);
        var pairs = agentToEmployee.ToArray();
        var registered = registeredAgentKeys.ToArray();
        if (pairs.Length == 0 || pairs.Any(x =>
                string.IsNullOrWhiteSpace(x.Key) || string.IsNullOrWhiteSpace(x.Value)) ||
            pairs.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count() != pairs.Length ||
            pairs.Select(x => x.Value).Distinct(StringComparer.Ordinal).Count() != pairs.Length ||
            registered.Distinct(StringComparer.Ordinal).Count() != registered.Length ||
            !pairs.Select(x => x.Key).ToHashSet(StringComparer.Ordinal)
                .SetEquals(registered))
            throw new ArgumentException("Agent-to-employee mapping is not a complete one-to-one mapping.", nameof(agentToEmployee));
        AgentToEmployee = pairs.ToFrozenDictionary(x => x.Key, x => x.Value,
            StringComparer.Ordinal);
    }

    public FrozenDictionary<string, string> AgentToEmployee { get; }
}
```

Mapping inputs are canonicalized once by trusted host configuration (trim, Unicode Form C, reject control/empty characters) before this exact ordinal constructor; collisions after normalization fail. Reusing an employee identity for two agents is rejected. Many-to-one requires an explicit policy change.

### Orthogonal accounting and evidence

The immutable reservation record keeps (a) lifecycle status; (b) original period and four accounting bucket identities; (c) accepted actual settlement record and calculation provenance; (d) reservation's current outstanding or carry exposure; (e) additional dispute exposure with a dedupe key; (f) correlated incidents and suspension state; (g) immutable pre-dispatch provenance and append-only post-dispatch observations. A conflict never overwrites the accepted actual. A reservation may be `Settled` with accepted actual and a separate disputed hold. Exposure is assigned to exactly one of `CurrentOutstanding`, `PriorPeriodCarry`, or `DisputeExposure`; ordinary hold moves to dispute protection atomically when dispute policy requires it. Settled actual is not an outstanding bucket. For each account: `Available = Limit - SettledAmount - CurrentOutstanding - PriorPeriodCarry - DisputeExposure`. Reservations keep the original period; carry/dispute keys include reservation identity so each outstanding amount is counted once per organization and employee.

Pre-dispatch correlation is immutable and includes request, execution, assignment, organization, employee, registered agent key, provider, requested model/tier/region or bound policy context, currency and admission timestamps. Provider request/completion IDs, observed model/tier/region, terminal stream evidence and usage are separate post-dispatch observations; they do not overwrite requested identity. Actual financial evidence retains the original usage record identity, actual pricing snapshot, validated status/category amounts/total, calculation time, evidence references and limitations. Unknown required evidence preserves protection.

Reservation provenance stores immutable identities and relevant values for both authorities: budget policy ID/approval reference; monetary-bound policy ID/approval reference; bound calculation input/context and result; verified input assessment; enforced output maximum; verified attempt maximum; provider/model/requested tier, region and currency; relevant billing/coverage evidence; calculated conservative bound; occurrence/admission time. Retain the immutable snapshots necessary to interpret a historical reservation after policy expiry. These snapshots are evidence, not a second calculator; all monetary formulas continue to use existing `IRequestCostBoundCalculator` and `IActualUsageCostCalculator`.

The following proposed data contracts capture the complete authority and evidence split. They use existing immutable financial input/result and usage-record contracts; stores defensively copy all list/dictionary inputs and return immutable snapshots.

```csharp
public enum BudgetReservationStatus
{
    Reserved = 1,
    Dispatched = 2,
    Unresolved = 3,
    Settled = 4,
    Released = 5
}

public sealed record BudgetReservationProvenance(
    RequestCostBoundPolicy MonetaryBoundPolicy,
    RequestCostBoundInput BoundCalculationInput,
    RequestCostBoundResult BoundCalculationResult,
    InputTokenBound VerifiedInputAssessment,
    long EnforcedMaximumOutputTokens,
    int VerifiedMaximumAttempts,
    string? RequestedRegion,
    string BillingPolicyEvidenceReference,
    decimal ConservativeBoundAmount,
    DateTimeOffset RequestOccurredAtUtc,
    DateTimeOffset AdmittedAtUtc);

public sealed record BudgetFinancialIncident(
    Guid IncidentId, Guid ReservationId, Guid RequestId,
    string OrganizationId, string EmployeeId, string Kind,
    string EvidenceIdentity, DateTimeOffset DetectedAtUtc,
    bool IsOpen, bool OrganizationSuspended, bool EmployeeSuspended);

public sealed record IncidentResolutionEvidence(
    Guid IncidentId, Guid ReservationId, Guid RequestId,
    string ApprovalAuthorityIdentity, string ApprovalReference,
    DateTimeOffset ApprovedAtUtc, string QualifyingEvidenceReference,
    string? AccountingAdjustmentReference, string SuspensionDisposition,
    string ResolutionIdentity);

public sealed record SettlementConflictEvidence(
    Guid ConflictId, Guid ReservationId, Guid RequestId,
    AcceptedActualSettlementEvidence AcceptedSettlement,
    UsageCostRecord? ConflictingActualRecord,
    string? ConflictingEvidenceReference, DateTimeOffset DetectedAtUtc,
    decimal DisputedProtectionAmount, BudgetFinancialIncident Incident,
    string DeduplicationIdentity);

public sealed class BudgetReservationSnapshot
{
    public BudgetReservationSnapshot(Guid reservationId,
        PreDispatchCorrelation correlation,
        BudgetPolicyApprovalProvenance budgetPolicy,
        BudgetReservationProvenance provenance,
        BudgetReservationStatus status,
        AuthorizationConsumptionEvidence? authorizationConsumption,
        IEnumerable<ProviderDispatchObservation> observations,
        AcceptedActualSettlementEvidence? acceptedActual,
        decimal currentOutstanding, decimal priorPeriodCarry,
        decimal disputeExposure,
        IEnumerable<SettlementConflictEvidence> conflicts,
        IEnumerable<BudgetFinancialIncident> incidents)
    {
        ArgumentNullException.ThrowIfNull(correlation);
        ArgumentNullException.ThrowIfNull(budgetPolicy);
        ArgumentNullException.ThrowIfNull(provenance);
        ArgumentNullException.ThrowIfNull(observations);
        ArgumentNullException.ThrowIfNull(conflicts);
        ArgumentNullException.ThrowIfNull(incidents);
        if (reservationId == Guid.Empty || correlation.RequestId == Guid.Empty ||
            !Enum.IsDefined(status) || currentOutstanding < 0m ||
            priorPeriodCarry < 0m || disputeExposure < 0m)
            throw new ArgumentException("Invalid reservation snapshot.");

        ReservationId = reservationId;
        Correlation = correlation;
        BudgetPolicy = budgetPolicy;
        Provenance = provenance;
        Status = status;
        AuthorizationConsumption = authorizationConsumption;
        Observations = Array.AsReadOnly(observations.ToArray());
        AcceptedActual = acceptedActual;
        CurrentOutstanding = currentOutstanding;
        PriorPeriodCarry = priorPeriodCarry;
        DisputeExposure = disputeExposure;
        Conflicts = Array.AsReadOnly(conflicts.ToArray());
        Incidents = Array.AsReadOnly(incidents.ToArray());
    }

    public Guid ReservationId { get; }
    public PreDispatchCorrelation Correlation { get; }
    public BudgetPolicyApprovalProvenance BudgetPolicy { get; }
    public BudgetReservationProvenance Provenance { get; }
    public BudgetReservationStatus Status { get; }
    public AuthorizationConsumptionEvidence? AuthorizationConsumption { get; }
    public IReadOnlyList<ProviderDispatchObservation> Observations { get; }
    public AcceptedActualSettlementEvidence? AcceptedActual { get; }
    public decimal CurrentOutstanding { get; }
    public decimal PriorPeriodCarry { get; }
    public decimal DisputeExposure { get; }
    public IReadOnlyList<SettlementConflictEvidence> Conflicts { get; }
    public IReadOnlyList<BudgetFinancialIncident> Incidents { get; }
}
```

The original accepted evidence is retained as `AcceptedActual`; a conflict embeds that accepted evidence and separately stores the competing record/reference, detected time, reservation/request, protection amount, incident and deduplication identity. Equivalent duplicate conflict operations cannot add protection. Resolution is a new CEO-approved correlated evidence record; it cannot overwrite history or clear unrelated incidents. `CurrentOutstanding`, `PriorPeriodCarry` and `DisputeExposure` are mutually exclusive exposure buckets; accepted actuals are separately represented in `SettledAmount`.

### Dispatch-specific result and authorization consumption

Authorization consumption is mandatory and represented by store-maintained immutable prerequisite state keyed to exact reservation and request. Store state records successful consumption evidence, scope, issue/expiry/consumption times and unique outcome. Audit alone is insufficient. Duplicate consumption is rejected as a new authorization; exact replay may be reported as `AlreadyConsumed` but cannot grant dispatch. Mismatch, expiry, cancellation, suspension, or failed/audited consumption cannot dispatch. If authorization was consumed but persistence/audit fails, do not send and retain the reservation. If dispatch fails after consumption, do not send; release only on authoritative proof the terminal send was never entered and reservation remains Reserved.

```csharp
public enum DispatchDisposition
{
    AuthorizedFirstDispatch = 1,
    AlreadyDispatched = 2,
    InvalidReservationState = 3,
    InvalidOwnership = 4,
    AuthorizationNotConsumed = 5,
    AuthorizationMismatch = 6,
    AuthorizationExpired = 7,
    SuspendedScope = 8,
    OperationalFailure = 9
}

public sealed record DispatchAuthorizationResult(DispatchDisposition Disposition,
    Guid ReservationId, Guid RequestId, DateTimeOffset EvaluatedAtUtc, string? Reason)
{
    public bool MayTransmit => Disposition == DispatchDisposition.AuthorizedFirstDispatch;
}

public sealed record AuthorizationConsumptionEvidence(Guid ReservationId,
    Guid RequestId, Guid AuthorizationId, string Provider, string Model,
    string ProcessingTier, DateTimeOffset IssuedAtUtc,
    DateTimeOffset ExpiresAtUtc, DateTimeOffset ConsumedAtUtc,
    bool Succeeded, string EvidenceReference);
```

Only one atomic store operation can create the first successful result while publishing `Reserved → Dispatched`. All other results have `MayTransmit == false`; exactly one concurrent contender can authorize a terminal send. This is an in-process decision immediately before an external operation, not distributed atomicity or exactly-once provider delivery. Dispatch must reject if consumption is absent/failed, belongs to another request/reservation/authorization, is expired at dispatch time, or any organization/employee incident suspension applies.

### Settlement, dispute, incident and store ports

Settlement service is separate from dispatch ownership. It accepts a request ID and trusted evidence trigger only; it looks up the reservation tombstone and original `IUsageRecorder` record, checks unique request correlation and the complete original identity, and calls the existing actual-cost calculator. It accepts no owner handle, no caller-supplied amount as authority, and has no authorize/bind/release method. Request IDs are host-generated unique IDs within the trusted process; settlement is restricted to internal host composition and validates request ID against reservation, execution/assignment, org/employee, agent/provider, requested versus observed identities and original record. This process-boundary trust does not make the ID itself a secret capability.

```csharp
public interface IBudgetReservationStore
{
    BudgetReservationResult TryReserve(BudgetReservationRequest request);
    bool RecordAuthorizationConsumption(BudgetReservationHandle owner,
        AuthorizationConsumptionEvidence evidence);
    DispatchAuthorizationResult AuthorizeFirstDispatch(BudgetReservationHandle owner,
        Guid requestId, DateTimeOffset dispatchAtUtc);
    BudgetOperationResult ReleaseConfirmedNoDispatch(BudgetReservationHandle owner,
        DateTimeOffset releasedAtUtc, string evidenceReference);
    BudgetOperationResult MarkUnresolved(Guid requestId, DateTimeOffset atUtc,
        string reasonCode);
    BudgetSettlementResult SettleRecordedUsage(AuthoritativeActualSettlement settlement);
    BudgetAccountSnapshot GetSnapshot(string organizationId, string employeeId,
        BudgetPeriod period);
}

public interface ITrustedBudgetSettlementService
{
    BudgetSettlementResult SettleRecordedUsage(Guid requestId,
        DateTimeOffset calculatedAtUtc);
    BudgetOperationResult PreserveUnresolved(Guid requestId, string reasonCode,
        DateTimeOffset occurredAtUtc);
}
```

`RecordAuthorizationConsumption` validates owner and exact correlation and atomically stores successful prerequisite state with its audit; false/failure never qualifies. `AuthorizeFirstDispatch` returns the dispatch-specific result and cannot reuse a duplicate accounting success. `MarkUnresolved` and settlement use request correlation only within the internal trusted composition and cannot release an undispatched hold. Store verifies derived actual evidence matches the original reservation. Store mutations publish audit and financial state atomically or publish neither; operational failures are explicit.

A rejected pre-reservation event has a nullable `ReservationId`; invented GUIDs are prohibited. Audit event types encode required identities: pre-reservation rejection requires request ID, applicable policy identity (when resolved), trusted employee/org (when resolved), and reason; accepted reservation/lifecycle event requires real reservation ID and matching request; settlement/conflict/incident requires reservation and request plus evidence/incident identities; suspension resolution requires CEO approval evidence and explicit scope/disposition. Never log owner tokens or sensitive payloads.

The immutable evidence shapes are distinct; they are not a second ledger or price calculator:

```csharp
using Organization.Contracts.Usage;

public sealed record PreDispatchCorrelation(
    Guid RequestId, Guid? ExecutionId, Guid? AssignmentId,
    string OrganizationId, string EmployeeId, string RegisteredAgentKey,
    string Provider, string RequestedModel, string RequestedProcessingTier,
    string? RequestedRegion, string Currency,
    DateTimeOffset RequestOccurredAtUtc, DateTimeOffset AdmittedAtUtc);

public sealed record ProviderDispatchObservation(
    Guid RequestId, string? ProviderRequestId, string? ProviderCompletionId,
    string? ObservedModel, string? ObservedProcessingTier,
    string? ObservedRegion, string? StreamingTerminalEvidenceReference,
    string? UsageEvidenceReference, DateTimeOffset ObservedAtUtc);

public sealed record AcceptedActualSettlementEvidence(
    Guid ReservationId, Guid RequestId, TokenUsageRecord OriginalUsageRecord,
    UsageCostRecord ActualRecord, string PricingSnapshotId,
    string ValidatedFinancialStatus, string Currency,
    decimal AuthoritativeTotal, DateTimeOffset CalculatedAtUtc,
    string EvidenceReference, string Limitations);

public sealed record BudgetExposureComponents(
    decimal SettledAmount, decimal CurrentOutstanding,
    decimal PriorPeriodCarry, decimal DisputeExposure)
{
    public decimal Available(decimal limit) => checked(limit - SettledAmount
        - CurrentOutstanding - PriorPeriodCarry - DisputeExposure);
}
```

A conflict stores the original accepted record/reference separately from the candidate record/reference; equivalent repeated evidence has the same deduplication identity and cannot add another hold. A later explicitly authorized resolution appends resolution evidence, adjusts only the justified accepted accounting, removes only the resolved protection, and clears only the correlated incident/suspension scope after CEO approval and explicit disposition.

### Employee mapping and monetary-policy wrapper

For the initial four registered agents, mapping is one-to-one: each normalized agent key maps to one distinct employee budget identity. Reject duplicates in either direction, normalization collisions, unknown/missing agents, missing/extra allocations, duplicate policy intervals/references and allocations that do not match mapping. Future many-to-one identity requires an explicit policy change; it is not implied by shared allocation values.

`TrustedRequestCostBoundPolicy` must not duplicate mutable shared interval/approval properties that contradict `RequestCostBoundPolicy`. The underlying `RequestCostBoundPolicy` remains the sole authority for policy ID, provider/model/tier, currency, rates, bounds, effective/expiry and approval reference. A wrapper carries only separately governed coverage provenance. The following proposed shape derives shared policy values only from `CalculationPolicy`; construction rejects evidence tied to another policy identity or approval reference:

```csharp
using System.Collections.Frozen;
using Organization.Contracts.Financial;

public sealed record RequestCostBoundCoverageEvidence(
    Guid BoundPolicyId,
    string BoundPolicyApprovalReference,
    IReadOnlySet<BillableCostDimension> ReviewedDimensions,
    string CoverageEvidenceReference,
    string CoverageReviewApprovalReference,
    DateTimeOffset ReviewedAtUtc);

public sealed class TrustedRequestCostBoundPolicy
{
    public TrustedRequestCostBoundPolicy(RequestCostBoundPolicy calculationPolicy,
        RequestCostBoundCoverageEvidence coverage)
    {
        ArgumentNullException.ThrowIfNull(calculationPolicy);
        ArgumentNullException.ThrowIfNull(coverage);
        ArgumentNullException.ThrowIfNull(coverage.ReviewedDimensions);
        if (coverage.BoundPolicyId != calculationPolicy.PolicyId ||
            !StringComparer.Ordinal.Equals(coverage.BoundPolicyApprovalReference,
                calculationPolicy.ApprovalReference))
            throw new ArgumentException("Coverage evidence does not match the bound policy.", nameof(coverage));
        ArgumentException.ThrowIfNullOrWhiteSpace(coverage.CoverageEvidenceReference);
        ArgumentException.ThrowIfNullOrWhiteSpace(coverage.CoverageReviewApprovalReference);
        if (coverage.ReviewedAtUtc == default ||
            coverage.ReviewedDimensions.Any(x => !Enum.IsDefined(x)) ||
            Enum.GetValues<BillableCostDimension>().Except(coverage.ReviewedDimensions).Any())
            throw new ArgumentException("Coverage evidence is incomplete or invalid.", nameof(coverage));

        CalculationPolicy = calculationPolicy;
        Coverage = coverage with
        {
            ReviewedDimensions = coverage.ReviewedDimensions.ToFrozenSet()
        };
    }

    public RequestCostBoundPolicy CalculationPolicy { get; }
    public RequestCostBoundCoverageEvidence Coverage { get; }
}
```

The `RequestCostBoundPolicy` remains the sole source of policy ID, provider/model/tier, currency, rates, bounds, effective/expiry and bound-policy approval reference; do not mirror them as wrapper properties. A dimensions enum is only a checklist, not proof actual provider billing covers those dimensions. The coverage review reference is distinct evidence that must itself be human-controlled and tied to the same policy identity/version. The current real-provider billing blocker remains.

### Lifecycle/rollover-specific invariants

An immutable finite policy collection may include multiple explicitly approved UTC calendar-month policies. Missing policy at a month boundary denies new reservations; it does not remove existing financial state or prevent qualifying settlement of an already-dispatched request. Every unsettled reservation, regardless of `Reserved`, `Dispatched`, or `Unresolved`, carries to the new period. Disputed exposure is carried separately and deduplicated; accepted settled historical expenditure is not carried as outstanding. When settlement resolves an old reservation, actual cost posts to the original period and its carry is atomically removed; historical audit remains. If carry exceeds next-period limit, availability is negative and admission is denied, but this alone is not an over-bound provider incident. Suspension continues across periods until explicit CEO-approved resolution with correlated authoritative evidence, required adjustment and explicit disposition.

### Future testing footprint

The existing test project excludes `Budget/**`; do not change that project file in this design assignment. New budget tests belong under `tests/AgentEvaluationTests/Financial/` (e.g. `BudgetPolicyTests.cs`, `BudgetPeriodTests.cs`, `InMemoryBudgetReservationStoreTests.cs`, `BudgetReservationConcurrencyTests.cs`, `BudgetReservationLifecycleTests.cs`). Gate and composition tests should use existing included appropriate directories. Discovery acceptance must show each new test is actually executed, with no excluded budget folder or test rename substituting for execution.

These contracts preserve BUD-ADR-001–019, synthetic-only execution and the prohibition on production inference. They do not approve actual allocations, provider billing coverage, or production authorization.