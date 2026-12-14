# Proposed budget contract specification

**Status:** proposed design, not compiled or implemented. Existing APIs are cited; types below are new proposals. No external API or package is introduced. Use the repository target `net10.0`, nullable enabled, BCL collections/time/numerics, and existing financial contracts. Pattern labels: **Ports and Adapters** (Application interfaces / Infrastructure adapter), **Immutable Value Object** (period and snapshots), **Atomic Unit of Work** (store operations), **Policy Resolver** (trusted policy selection), **Capability Handle** (owner token).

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

## Proposed contracts (new; specification only)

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

The contracts are **not independently compiled or runtime-tested** in A. Independent review must validate C# details before implementation.