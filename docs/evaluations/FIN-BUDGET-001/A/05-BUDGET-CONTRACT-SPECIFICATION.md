# FIN-BUDGET-001A normative proposed contract specification

**Status:** Sole normative proposed C# contract source for FIN-BUDGET-001A. The former contents of `../05-BUDGET-CONTRACT-SPECIFICATION.md` are historical in Git; this consolidated specification replaces them. No other document defines competing C# declarations. These are design contracts, not implementations. BUD-ADR-001–019 remain binding. No durable store, second financial ledger, dependency, provider request, real allocation or production authorization is introduced.

## Existing repository authorities

| Existing type | Actual definition | Reused responsibility |
|---|---|---|
| `ProviderRequestAuthorization` | `src/Organization.Contracts/Security/ProviderRequestAuthorization.cs` | Immutable per-call authorization; its unique `RequestId` identifies the one issuance. Includes execution/assignment, agent, provider/model/tier, output cap, streaming flag, issued and expiry timestamps. No AuthorizationId exists. |
| `IProviderRequestAuthorizationContext` | `src/Organization.Application/Interfaces/Security/IProviderRequestAuthorizationContext.cs` | Existing AsyncLocal scope and RequestId-only consume. Proposed extension below adds owner binding and evidence-returning consume. |
| `RequestCostBoundInput`, `RequestCostBoundPolicy`, `RequestCostBoundResult`, `InputTokenBound` | `src/Organization.Contracts/Financial/` | Existing bound input, policy, output and verified-vs-estimated input assessment. |
| `TokenUsageRecord` | `src/Organization.Contracts/Usage/TokenUsageRecord.cs` | Original observed usage evidence. |
| `UsageCostRecord` | `src/Organization.Contracts/Financial/UsageCostRecord.cs` | Existing actual/estimated financial calculation record. |
| `IRequestCostBoundCalculator` | `src/Organization.Application/Interfaces/Financial/IRequestCostBoundCalculator.cs` | Sole conservative request-bound calculation authority. |
| `IActualUsageCostCalculator` | `src/Organization.Application/Interfaces/Financial/IActualUsageCostCalculator.cs` | Sole actual-cost calculation authority. |
| `IUsageRecorder` | `src/Organization.Application/Interfaces/Usages/IUsageRecorder.cs` | Original usage-record evidence store. |
| `IFinancialUsageRecorder` | `src/Organization.Application/Interfaces/Usage/IFinancialUsageRecorder.cs` | Existing evidence/reporting store, not budget ledger or settlement permission. |

`ProviderRequestAuthorizationContext` currently uses `AsyncLocal`, `TimeProvider`, and one-shot RequestId consumption. Streaming authorization scope does not survive final usage recording. Settlement therefore locates reservation tombstones by original RequestId and validates original `IUsageRecorder` evidence; it never requires owner handle or live AsyncLocal scope.

## Ownership, repository footprint, conventions

| Types | Intended project/file | Namespace | Trust/validation owner and consumers |
|---|---|---|---|
| Value objects, policy/mapping/evidence/results/snapshots/audit | `Organization.Contracts/Financial/BudgetContracts.cs` | `Organization.Contracts.Financial` | Constructor checks structural validity; trusted Application/host validates provenance and cross-record match. Consumed by Application, Infrastructure, AI.OpenAI, Runtime and WebAPI. |
| Store/reservation/settlement/resolver/authorization ports | `Organization.Application/Interfaces/Financial/IBudgetReservationContracts.cs` | `Organization.Application.Interfaces.Financial` | Ports only. Application orchestrates; Infrastructure implements store; AI.OpenAI gate uses reservation service; Runtime uses settlement service; WebAPI composes singletons. |
| Authorization contract extension | same Application file/namespace | Application extends existing `IProviderRequestAuthorizationContext` | Implemented by existing Runtime `ProviderRequestAuthorizationContext` with injected `TimeProvider`. |

**Patterns:** Immutable Value Object, Defensive Copy/Frozen Collection, Ports and Adapters, Capability Handle, Atomic Unit of Work, Explicit Result, Append-Only Evidence. No extra service/framework is implied. Nullable enabled; all collections are copied/frozen. A CEO reference/string alone is not proof: host trust is established only through the existing human-controlled configuration/change review process.

### Type-by-type ownership and contract responsibilities

`C` = `Organization.Contracts/Financial/BudgetContracts.cs`, namespace `Organization.Contracts.Financial`, owning project `Organization.Contracts`; `A` = `Organization.Application/Interfaces/Financial/IBudgetReservationContracts.cs`, namespace `Organization.Application.Interfaces.Financial`, owning project `Organization.Application`. Required imports are shown above each extracted declaration block. Existing dependencies are the existing cost-bound, usage, security-authorization and `TimeProvider` authorities named below; no proposed domain type is stubbed.

| Proposed type | Target | Validation and mutability | Trust boundary, dependencies, consumers |
|---|---|---|---|
| `BudgetPeriod` | C | Validating constructor; default invalid; immutable UTC value; checked calendar boundaries. | Domain value; no external authority. All policy, reservation, account, audit and reporting consumers. |
| `BudgetIdentityMapping` | C | Constructor validates nonempty one-to-one registered agent/employee mapping; freezes map and identity set. | Host supplies trusted organization and registry identities; reservation service/resolver consumes. |
| `BudgetPolicyApprovalProvenance` | C | Immutable record; collection validates IDs, USD, allocations, times, evidence and production-disabled state; allocation map is frozen when the trusted collection is constructed. | Carries human CEO approval reference and immutable policy identity, but strings alone do not prove approval. Policy collection, reservation and snapshot consume. |
| `ImmutableBudgetPolicyCollection` | C | Validates single organization, exact employee allocations, uniqueness, effective intervals and approvals; immutable frozen month map; admission requires approval/effectivity at trusted instant. | Trusted host configuration boundary; Application resolver and reservation service consume. |
| `BillableCostDimension` | C | Closed enum; coverage validator rejects undefined or unreviewed dimensions. | Trusted cost-bound policy review; resolver consumes. |
| `RequestCostBoundCoverageEvidence` | C | Immutable record with frozen reviewed dimensions; wrapper validates policy/evidence identities and complete dimension coverage. | Host-reviewed evidence; ties to existing `RequestCostBoundPolicy`; resolver consumes. |
| `TrustedRequestCostBoundPolicy` | C | Validates coverage-to-policy match; immutable wrapper. | Trusted resolver only; references existing policy/calculator contracts; reservation service consumes. |
| `BudgetReservationHandle` | C | Immutable owner capability; `EnsureValid` rejects empty IDs/token. | Secret in-process capability; gate-facing service/store only; never snapshot/audit/log output. |
| `UsageExecutionContextSnapshot` | C | Immutable nullable execution/assignment correlation. | Captured trusted context; reservation service consumes. |
| `PreDispatchCorrelation` | C | Immutable requested identity; store validates required IDs and strings. | Authorization/gate scope; provider observations cannot overwrite it. |
| `MonetaryBoundProvenance` | C | Immutable evidence references existing input/policy/result plus verified input; trusted store validates consistency and positive finite monetary bound. | Existing `IRequestCostBoundCalculator`, `RequestCostBoundInput`, `RequestCostBoundResult`, `InputTokenBound`; gate/reservation service consumes. |
| `BudgetReservationRequest` | C | Immutable request; trusted service revalidates period, admission, identity and both policy provenances. | Gate-facing service to store only. |
| `BudgetReservationStatus` | C | Closed lifecycle enum; store enforces legal transitions. | Store is state authority; gate/settlement consume snapshots/results. |
| `BudgetReservationDisposition` | C | Closed result enum; result shape never grants dispatch. | Store/service result for gate; rejection is audited. |
| `BudgetReservationResult` | C | Immutable explicit result; `Created` requires both created disposition and owner handle. | Store to trusted gate; owner handle stays private. |
| `AuthorizationConsumptionEvidence` | C | Immutable; `EnsureValid` enforces identities and issue/consume/expiry ordering; context supplies trusted time. | Extended existing authorization context and store; no caller-supplied time. |
| `DispatchDisposition` | C | Closed disposition enum. | Store evaluates atomic first transition; gate checks immediate trusted return only. |
| `DispatchAuthorizationResult` | C | Immutable constructor rejects invalid enum/default IDs/time; `MayTransmit` is only a structural flag. | Direct call provenance required; DTO alone, replay or reconstruction never authorizes send. |
| `BudgetOperationDisposition` | C | Closed result enum; duplicate is not dispatch authority. | Store/service and gate/settlement consume. |
| `BudgetOperationResult` | C | Immutable explicit result; duplicate may be idempotent but never send permission. | Store to trusted caller. |
| `ProviderDispatchObservation` | C | Immutable nullable provider-observation record; store validates request correlation/time. | Gate/runtime records facts only; does not mutate requested identity. |
| `BudgetSettlementEvidence` | C | Immutable authoritative evidence; trusted settlement service recalculates and validates actual record, pricing snapshot, request and bound. | Existing `IUsageRecorder` and `IActualUsageCostCalculator`; trusted settlement service/store consume. |
| `BudgetSettlementDisposition` | C | Closed result enum distinguishes settled, unresolved, conflict, incident and rejection. | Trusted settlement service to caller; unknown/estimated never settles. |
| `BudgetSettlementResult` | C | Immutable result with nullable accepted amount/incident; no caller-provided authority. | Trusted settlement service to runtime/host. |
| `SettlementConflictEvidence` | C | Immutable conflict record with accepted evidence, candidate/reference, dedupe identity and dispute protection. | Store appends conflict; trusted CEO resolution consumes. |
| `BudgetFinancialIncident` | C | Immutable incident/suspension evidence with request, org and employee correlation. | Store-created; incident resolution and account snapshot consume. |
| `IncidentResolutionEvidence` | C | Immutable append-only CEO approval, qualifying evidence and adjustment/disposition references. | Trusted human approval path only; store applies correlated resolution. |
| `FinancialExposureComponents` | C | Immutable four-bucket value; validates nonnegative components and checked available calculation. | Store aggregates; snapshots/reporting consume. |
| `BudgetReservationSnapshot` | C | Constructor validates state/exposure exclusivity and defensively copies observation, conflict, incident and incident-resolution histories; no owner token. | Trusted store query only; settlement, reports and account snapshot consume. |
| `BudgetAuditEventKind` | C | Closed event enum; validator rejects unknown kinds. | Store-generated evidence; audit consumer/reporting only. |
| `BudgetAuditEvent` | C | Nullable reservation for pre-reservation rejection; per-event identity/state/evidence checks; immutable record. | Store audit before any dispatch authorization; never contains capability, credentials, prompt or payload. |
| `BudgetAccountSnapshot` | C | Validates period/currency/limits; computes available from four components; defensive copies reservation, dispute, incident, resolution and audit evidence. | Read-only trusted store query; no mutable balance authority. |
| `RequestCostBoundPolicyQuery` | A | Immutable request parameters; resolver rejects missing/unsupported identity. | Gate to trusted resolver; existing calculator/policy catalog authority. |
| `IRequestCostBoundPolicyResolver` | A | Resolves trusted policy/coverage pair; failure is explicit. | Host-registered trusted singleton; gate-facing reservation service consumes. |
| `IBudgetReservationStore` | A | Port requires validated atomic transitions, request-ID lookup and immutable snapshots. | Infrastructure implementation; only trusted Application composition resolves it. |
| `IBudgetReservationService` | A | Port owns reserve/bind/consume/dispatch/release orchestration. | Existing AI.OpenAI provider gate; existing authorization context and store. |
| `ITrustedBudgetSettlementService` | A | Port settles recorded usage or preserves unresolved exposure using request ID. | Runtime/stream-finalization composition; existing usage recorder and actual-cost calculator. |
| `IBudgetProviderRequestAuthorizationContext` | A | Extends existing context with owner binding and evidence-returning one-time consumption. | Implemented by existing Runtime context with injected `TimeProvider`; not caller timestamped. |

All C records are immutable snapshots/values; record positional `init` members create copies rather than mutating existing evidence. Snapshot collections are copied to read-only wrappers and policy sets/maps are frozen. A and C types remain proposed. Store atomicity, race safety, audit durability and external transmission are not established by this type-level specification.


## Contracts — `Organization.Contracts.Financial`

**File:** `Organization.Contracts/Financial/BudgetContracts.cs`. **Required imports:** `System`, `System.Collections.Generic`, `System.Linq`, `System.Collections.Frozen`, `Organization.Contracts.Security`, `Organization.Contracts.Usage`. Structural validation is local; trusted approval validation is host-owned. Owner capability is never included in snapshots/audit.

**Patterns:** Immutable Value Object, Defensive Copy, Domain Value Object.

```csharp
using System;
using System.Collections.Generic;
using System.Linq;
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
        Year = year; Month = month; _valid = true;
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
        EnsureValid(); var utc = value.ToUniversalTime();
        return utc.Year == Year && utc.Month == Month;
    }
    public int CompareTo(BudgetPeriod other)
    {
        EnsureValid(); other.EnsureValid();
        var y = Year.CompareTo(other.Year); return y != 0 ? y : Month.CompareTo(other.Month);
    }
    public static BudgetPeriod FromUtc(DateTimeOffset value)
    {
        var utc = value.ToUniversalTime(); return new(utc.Year, utc.Month);
    }
}

public sealed class BudgetIdentityMapping
{
    public BudgetIdentityMapping(string organizationId,
        IEnumerable<KeyValuePair<string, string>> agentToEmployee,
        IEnumerable<string> registeredAgentKeys)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(organizationId);
        ArgumentNullException.ThrowIfNull(agentToEmployee);
        ArgumentNullException.ThrowIfNull(registeredAgentKeys);
        var pairs = agentToEmployee.ToArray(); var keys = registeredAgentKeys.ToArray();
        if (pairs.Length == 0 || pairs.Any(x => string.IsNullOrWhiteSpace(x.Key) || string.IsNullOrWhiteSpace(x.Value)) ||
            pairs.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count() != pairs.Length ||
            pairs.Select(x => x.Value).Distinct(StringComparer.Ordinal).Count() != pairs.Length ||
            keys.Distinct(StringComparer.Ordinal).Count() != keys.Length ||
            !pairs.Select(x => x.Key).ToHashSet(StringComparer.Ordinal).SetEquals(keys))
            throw new ArgumentException("Agent mapping must be complete and one-to-one.", nameof(agentToEmployee));
        OrganizationId = organizationId;
        AgentToEmployee = pairs.ToFrozenDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        EmployeeIds = pairs.Select(x => x.Value).ToFrozenSet(StringComparer.Ordinal);
    }
    public string OrganizationId { get; }
    public FrozenDictionary<string, string> AgentToEmployee { get; }
    public FrozenSet<string> EmployeeIds { get; }
    public bool TryResolveEmployeeId(string key, out string employeeId) => AgentToEmployee.TryGetValue(key, out employeeId!);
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
        ArgumentException.ThrowIfNullOrWhiteSpace(trustedOrganizationId);
        ArgumentNullException.ThrowIfNull(mapping); ArgumentNullException.ThrowIfNull(policies);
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
        TrustedOrganizationId = trustedOrganizationId; IdentityMapping = mapping;
    }
    public string TrustedOrganizationId { get; }
    public BudgetIdentityMapping IdentityMapping { get; }
    public IReadOnlyCollection<BudgetPolicyApprovalProvenance> Policies => _periods.Values;
    public BudgetPolicyApprovalProvenance ResolveForAdmission(string organizationId,
        BudgetPeriod period, DateTimeOffset admissionAtUtc)
    {
        period.EnsureValid(); var now = admissionAtUtc.ToUniversalTime();
        if (!StringComparer.Ordinal.Equals(organizationId, TrustedOrganizationId))
            throw new InvalidOperationException("Wrong organization.");
        if (!period.Contains(now)) throw new ArgumentException("Admission is outside selected UTC period.", nameof(admissionAtUtc));
        if (!_periods.TryGetValue(period, out var policy)) throw new InvalidOperationException("No approved policy for period.");
        if (now < policy.ApprovedAtUtc || now < policy.EffectiveFromUtc || now >= policy.EffectiveUntilUtc)
            throw new InvalidOperationException("Policy is not approved and effective at admission.");
        return policy;
    }
    private static BudgetPolicyApprovalProvenance ValidateAndFreeze(BudgetPolicyApprovalProvenance p)
    {
        ArgumentNullException.ThrowIfNull(p); p.Period.EnsureValid(); ArgumentNullException.ThrowIfNull(p.EmployeeAllocations);
        ArgumentException.ThrowIfNullOrWhiteSpace(p.PolicyEvidenceIdentity);
        ArgumentException.ThrowIfNullOrWhiteSpace(p.OrganizationId); ArgumentException.ThrowIfNullOrWhiteSpace(p.Currency);
        ArgumentException.ThrowIfNullOrWhiteSpace(p.ApprovalAuthorityIdentity); ArgumentException.ThrowIfNullOrWhiteSpace(p.ApprovalReference);
        ArgumentException.ThrowIfNullOrWhiteSpace(p.TrustedConfigurationEvidenceReference);
        if (p.PolicyId == Guid.Empty || p.Currency != "USD" || p.OrganizationLimit < 0m ||
            p.ApprovedAtUtc == default || p.EffectiveFromUtc == default || p.EffectiveUntilUtc <= p.EffectiveFromUtc ||
            !p.Period.Contains(p.EffectiveFromUtc) || (p.Period.EndExclusiveUtc is { } end && p.EffectiveUntilUtc > end) ||
            p.ProductionAuthorized) throw new ArgumentException("Invalid budget policy; production authorization is prohibited.", nameof(p));
        decimal total = 0m;
        checked { foreach (var a in p.EmployeeAllocations) { if (string.IsNullOrWhiteSpace(a.Key) || a.Value < 0m) throw new ArgumentException("Invalid allocation."); total += a.Value; } }
        if (total > p.OrganizationLimit) throw new ArgumentException("Allocations exceed organization limit.", nameof(p));
        return p with { ApprovedAtUtc = p.ApprovedAtUtc.ToUniversalTime(), EffectiveFromUtc = p.EffectiveFromUtc.ToUniversalTime(),
            EffectiveUntilUtc = p.EffectiveUntilUtc.ToUniversalTime(), EmployeeAllocations = p.EmployeeAllocations.ToFrozenDictionary(StringComparer.Ordinal) };
    }
}

public enum BillableCostDimension { Endpoint=1, Region=2, ProcessingTier=3, OrdinaryInput=4, CachedInput=5, CacheWriteAndRetention=6, OutputAndReasoning=7, ModalityAndRendering=8, ToolAndAttemptFees=9, RetryAndAttemptCount=10, BackgroundOrContinuation=11, AccountPremiumAndTax=12, CurrencyAndRates=13 }
public sealed record RequestCostBoundCoverageEvidence(Guid BoundPolicyId, string BoundPolicyApprovalReference,
    string PolicyEvidenceIdentity, FrozenSet<BillableCostDimension> ReviewedDimensions,
    string CoverageEvidenceReference, string CoverageReviewApprovalReference, DateTimeOffset ReviewedAtUtc);
public sealed class TrustedRequestCostBoundPolicy
{
    public TrustedRequestCostBoundPolicy(RequestCostBoundPolicy calculationPolicy, RequestCostBoundCoverageEvidence coverage)
    {
        ArgumentNullException.ThrowIfNull(calculationPolicy); ArgumentNullException.ThrowIfNull(coverage);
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
        CalculationPolicy = calculationPolicy; Coverage = coverage;
    }
    public RequestCostBoundPolicy CalculationPolicy { get; }
    public RequestCostBoundCoverageEvidence Coverage { get; }
}

public sealed record BudgetReservationHandle(Guid ReservationId, Guid OwnerToken, Guid RequestId)
{
    public void EnsureValid() { if (ReservationId == Guid.Empty || OwnerToken == Guid.Empty || RequestId == Guid.Empty) throw new InvalidOperationException("Invalid owner capability."); }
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

public enum BudgetReservationStatus { Reserved=1, Dispatched=2, Unresolved=3, Settled=4, Released=5 }
public enum BudgetReservationDisposition { Created=1, Rejected=2, DuplicateRequest=3, Conflict=4, SuspendedScope=5, MissingPolicy=6, InsufficientCapacity=7, InvalidRequest=8, OperationalFailure=9 }
public sealed record BudgetReservationResult(BudgetReservationDisposition Disposition,
    BudgetReservationHandle? OwnerHandle, Guid? ReservationId, string Reason)
{ public bool Created => Disposition == BudgetReservationDisposition.Created && OwnerHandle is not null; }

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
public enum DispatchDisposition { AuthorizedFirstDispatch=1, AlreadyDispatched=2, InvalidReservationState=3, InvalidOwnership=4, AuthorizationNotConsumed=5, AuthorizationMismatch=6, AuthorizationExpired=7, SuspendedScope=8, OperationalFailure=9 }
public sealed class DispatchAuthorizationResult
{
    public DispatchAuthorizationResult(DispatchDisposition disposition, Guid reservationId, Guid requestId,
        DateTimeOffset evaluatedAtUtc, string? reason)
    {
        if (!Enum.IsDefined(disposition) || reservationId == Guid.Empty || requestId == Guid.Empty || evaluatedAtUtc == default)
            throw new ArgumentException("Invalid dispatch result.");
        Disposition=disposition; ReservationId=reservationId; RequestId=requestId; EvaluatedAtUtc=evaluatedAtUtc; Reason=reason;
    }
    public DispatchDisposition Disposition { get; }
    public Guid ReservationId { get; }
    public Guid RequestId { get; }
    public DateTimeOffset EvaluatedAtUtc { get; }
    public string? Reason { get; }
    public bool MayTransmit => Disposition == DispatchDisposition.AuthorizedFirstDispatch;
}
public enum BudgetOperationDisposition { Succeeded=1, Duplicate=2, Rejected=3, InvalidState=4, InvalidOwnership=5, SuspendedScope=6, OperationalFailure=7 }
public sealed record BudgetOperationResult(BudgetOperationDisposition Disposition, Guid RequestId, Guid? ReservationId, string Reason)
{ public bool Succeeded => Disposition is BudgetOperationDisposition.Succeeded or BudgetOperationDisposition.Duplicate; }

public sealed record ProviderDispatchObservation(Guid RequestId, string? ProviderRequestId,
    string? ProviderCompletionId, string? ObservedModel, string? ObservedProcessingTier,
    string? ObservedRegion, string? StreamingTerminalEvidenceReference, string? UsageEvidenceReference,
    DateTimeOffset ObservedAtUtc);
public sealed record BudgetSettlementEvidence(Guid ReservationId, Guid RequestId,
    TokenUsageRecord OriginalUsageRecord, UsageCostRecord ActualRecord, string PricingSnapshotIdentity,
    string ValidatedFinancialStatus, string Currency, decimal AuthoritativeTotal,
    DateTimeOffset CalculatedAtUtc, string EvidenceReference, string Limitations);
public enum BudgetSettlementDisposition { Settled=1, KnownZero=2, Unresolved=3, OverBoundIncident=4, IdenticalDuplicate=5, ConflictingEvidence=6, Rejected=7, SuspendedScope=8, OperationalFailure=9 }
public sealed record BudgetSettlementResult(BudgetSettlementDisposition Disposition,
    Guid RequestId, Guid? ReservationId, decimal? AcceptedActualAmount,
    decimal DisputeProtectionAmount, Guid? IncidentId, string Reason)
{ public bool Settled => Disposition is BudgetSettlementDisposition.Settled or BudgetSettlementDisposition.KnownZero or BudgetSettlementDisposition.IdenticalDuplicate; }
public sealed record SettlementConflictEvidence(Guid ConflictId, Guid ReservationId, Guid RequestId,
    BudgetSettlementEvidence AcceptedSettlement, UsageCostRecord? ConflictingActualRecord,
    string? ConflictingEvidenceReference, DateTimeOffset DetectedAtUtc,
    decimal DisputedProtectionAmount, Guid IncidentId, string DeduplicationIdentity);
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
        BudgetPeriod originalPeriod, BudgetPolicyApprovalProvenance budgetPolicy, MonetaryBoundProvenance monetaryBound,
        BudgetReservationStatus status, AuthorizationConsumptionEvidence? consumption,
        IEnumerable<ProviderDispatchObservation> observations, BudgetSettlementEvidence? acceptedActual,
        decimal currentOutstanding, decimal priorPeriodCarry, decimal disputeExposure,
        IEnumerable<SettlementConflictEvidence> conflicts, IEnumerable<BudgetFinancialIncident> incidents,
        IEnumerable<IncidentResolutionEvidence> resolutions)
    {
        ArgumentNullException.ThrowIfNull(correlation); ArgumentNullException.ThrowIfNull(budgetPolicy);
        ArgumentNullException.ThrowIfNull(monetaryBound); ArgumentNullException.ThrowIfNull(observations);
        ArgumentNullException.ThrowIfNull(conflicts); ArgumentNullException.ThrowIfNull(incidents);
        ArgumentNullException.ThrowIfNull(resolutions); originalPeriod.EnsureValid();
        if (reservationId == Guid.Empty || correlation.RequestId == Guid.Empty || !Enum.IsDefined(status) ||
            currentOutstanding < 0m || priorPeriodCarry < 0m || disputeExposure < 0m ||
            (currentOutstanding > 0m && priorPeriodCarry > 0m) ||
            (disputeExposure > 0m && (currentOutstanding > 0m || priorPeriodCarry > 0m)))
            throw new ArgumentException("Invalid reservation snapshot or double-counted exposure.");
        ReservationId=reservationId; Correlation=correlation; OriginalPeriod=originalPeriod;
        BudgetPolicy=budgetPolicy; MonetaryBound=monetaryBound; Status=status; AuthorizationConsumption=consumption;
        Observations=Array.AsReadOnly(observations.ToArray()); AcceptedActual=acceptedActual;
        CurrentOutstanding=currentOutstanding; PriorPeriodCarry=priorPeriodCarry; DisputeExposure=disputeExposure;
        Conflicts=Array.AsReadOnly(conflicts.ToArray()); Incidents=Array.AsReadOnly(incidents.ToArray());
        Resolutions=Array.AsReadOnly(resolutions.ToArray());
    }
    public Guid ReservationId { get; }
    public PreDispatchCorrelation Correlation { get; }
    public BudgetPeriod OriginalPeriod { get; }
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
}

public enum BudgetAuditEventKind { PreReservationRejected=1, ReservationApproved=2, AuthorizationConsumed=3, AuthorizationConsumptionRejected=4, DispatchAuthorized=5, DispatchRejected=6, ConfirmedPreDispatchRelease=7, UnresolvedExposure=8, ActualSettlement=9, DuplicateOperation=10, SettlementConflict=11, FinancialIncident=12, SpendingSuspended=13, IncidentResolved=14 }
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
            string.IsNullOrWhiteSpace(ReasonOrDisposition)) throw new InvalidOperationException("Invalid audit event.");
        OriginalPeriod?.EnsureValid();
        if (ReservationId == Guid.Empty || BudgetPolicyId == Guid.Empty || MonetaryBoundPolicyId == Guid.Empty || IncidentId == Guid.Empty)
            throw new InvalidOperationException("Absent audit identities must be null, not empty GUIDs.");
        var preReservation = Kind == BudgetAuditEventKind.PreReservationRejected;
        if (!preReservation && (ReservationId is null || OriginalPeriod is null || !StringComparer.Ordinal.Equals(Currency, "USD") ||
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
                Require(PreviousState is null && ResultingState == BudgetReservationStatus.Reserved &&
                    BudgetPolicyId is not null && !string.IsNullOrWhiteSpace(BudgetApprovalReference) &&
                    MonetaryBoundPolicyId is not null && !string.IsNullOrWhiteSpace(MonetaryBoundApprovalReference) && ReservedAmount is not null,
                    "Reservation approval requires initial state, both policy provenances, and reserved amount.");
                break;
            case BudgetAuditEventKind.AuthorizationConsumed:
                Require(PreviousState == BudgetReservationStatus.Reserved && ResultingState == BudgetReservationStatus.Reserved &&
                    !string.IsNullOrWhiteSpace(EvidenceReference), "Consumption requires matching reserved-state evidence.");
                break;
            case BudgetAuditEventKind.DispatchAuthorized:
                Require(PreviousState == BudgetReservationStatus.Reserved && ResultingState == BudgetReservationStatus.Dispatched &&
                    !string.IsNullOrWhiteSpace(EvidenceReference), "Dispatch authorization requires the first transition evidence.");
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
                Require(IncidentId is not null && DisputeExposure is not null &&
                    !string.IsNullOrWhiteSpace(EvidenceReference), "Conflict requires dispute and incident evidence.");
                break;
            case BudgetAuditEventKind.FinancialIncident:
            case BudgetAuditEventKind.SpendingSuspended:
                Require(IncidentId is not null && !string.IsNullOrWhiteSpace(EvidenceReference),
                    "Incident and suspension events require incident evidence.");
                break;
            case BudgetAuditEventKind.IncidentResolved:
                Require(IncidentId is not null && !string.IsNullOrWhiteSpace(BudgetApprovalReference) &&
                    !string.IsNullOrWhiteSpace(EvidenceReference), "Resolution requires CEO approval and qualifying evidence.");
                break;
            case BudgetAuditEventKind.PreReservationRejected:
                Require(ReservationId is null && PreviousState is null && ResultingState is null,
                    "Pre-reservation rejection has no reservation or lifecycle state.");
                break;
            case BudgetAuditEventKind.AuthorizationConsumptionRejected:
                Require(PreviousState == BudgetReservationStatus.Reserved && ResultingState == BudgetReservationStatus.Reserved &&
                    !string.IsNullOrWhiteSpace(EvidenceReference), "Rejected consumption requires unchanged reserved state and rejection evidence.");
                break;
            case BudgetAuditEventKind.DispatchRejected:
                Require(PreviousState == BudgetReservationStatus.Reserved && ResultingState == BudgetReservationStatus.Reserved &&
                    !string.IsNullOrWhiteSpace(EvidenceReference), "Rejected dispatch requires unchanged reserved state and rejection evidence.");
                break;
            case BudgetAuditEventKind.DuplicateOperation:
                Require(!string.IsNullOrWhiteSpace(EvidenceReference), "Duplicate operation requires reference to original evidence.");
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
        IEnumerable<IncidentResolutionEvidence> incidentResolutions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(organizationId); ArgumentException.ThrowIfNullOrWhiteSpace(employeeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(currency); period.EnsureValid();
        if (!StringComparer.Ordinal.Equals(currency, "USD")) throw new ArgumentException("Budget snapshots use USD.", nameof(currency));
        ArgumentNullException.ThrowIfNull(organizationExposure); ArgumentNullException.ThrowIfNull(employeeExposure);
        ArgumentNullException.ThrowIfNull(reservations); ArgumentNullException.ThrowIfNull(disputes);
        ArgumentNullException.ThrowIfNull(incidents); ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(incidentResolutions);
        if (organizationLimit < 0m || employeeLimit < 0m) throw new ArgumentOutOfRangeException(nameof(organizationLimit));
        OrganizationId=organizationId; EmployeeId=employeeId; Period=period; Currency=currency;
        OrganizationLimit=organizationLimit; OrganizationExposure=organizationExposure;
        OrganizationAvailable=organizationExposure.Available(organizationLimit); OrganizationSuspended=organizationSuspended;
        EmployeeLimit=employeeLimit; EmployeeExposure=employeeExposure;
        EmployeeAvailable=employeeExposure.Available(employeeLimit); EmployeeSuspended=employeeSuspended;
        Reservations=Array.AsReadOnly(reservations.ToArray()); Disputes=Array.AsReadOnly(disputes.ToArray());
        Incidents=Array.AsReadOnly(incidents.ToArray()); Audit=Array.AsReadOnly(audit.ToArray());
        IncidentResolutions=Array.AsReadOnly(incidentResolutions.ToArray());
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
}
```

**Contract interpretation:** `default(BudgetPeriod)` is invalid at every boundary. Month containment uses UTC year/month, and 9999-12 has no representable exclusive end. The policy collection is finite and immutable; it rejects a second organization, duplicate policy/evidence/approval identity or month, identity/allocation mismatch, and missing month on resolve. Admission uses a trusted `TimeProvider` instant: `ApprovedAtUtc <= admission < EffectiveUntilUtc` and `EffectiveFromUtc <= admission`; future approval cannot authorize an earlier reservation. Policy evidence identity binds approval to the selected immutable version. A structurally valid policy or approver string alone is not proof of CEO approval. Synthetic policies cannot be production authorized; actual allocations remain unapproved. No auto-renewal/default/hot reload.

Snapshot components are exactly `SettledAmount`, `CurrentOutstanding`, `PriorPeriodCarry`, `DisputeExposure`; available is checked `Limit - all four`. Current and carry never overlap; an ordinary hold moved to dispute is removed from current/carry. A settled actual can coexist with a distinct additional dispute hold. Dispute protection is at least the original bound and may rise to a qualifying greater candidate actual; equivalent conflict identity adds no repeat hold. Historical settled spend is not carry. A negative available caused by carry/dispute denies admission but is not itself an over-bound incident. Organization and employee transitions/audit are atomic. Snapshots copy every collection, including CEO incident-resolution evidence, and contain no owner token or mutable balance authority.

## Trusted evidence records

**Patterns:** Immutable Evidence Snapshot, Append-Only Evidence, Idempotent Conflict Identity. `ProviderDispatchObservation`, `BudgetSettlementEvidence`, `SettlementConflictEvidence`, `BudgetFinancialIncident`, and `IncidentResolutionEvidence` have their sole normative C# definitions in the Contracts code block above. Provider observations never overwrite requested/pre-dispatch identity; unknown provider IDs remain null. `BudgetSettlementEvidence` is produced by trusted service after lookup of original usage and recalculation by existing `IActualUsageCostCalculator`. Store/service validates all identities and pricing evidence; caller-supplied amounts are not authority. Conflict retains accepted evidence plus competing record/reference, detection time, protection, incident and deduplication key. CEO resolution appends evidence, performs only justified accounting adjustment and removes only correlated protection/suspension; unrelated incidents remain. Automatic resolution/escalation is prohibited.
## Application ports — `Organization.Application.Interfaces.Financial`

**File:** `Organization.Application/Interfaces/Financial/IBudgetReservationContracts.cs`. **Required imports:** `System`, `Organization.Contracts.Financial`, `Organization.Contracts.Security`, `Organization.Application.Interfaces.Security`. Application contracts are trusted in-process ports, never exposed to HTTP, tools or models. Store and authorization context use the host-injected `TimeProvider`; callers cannot provide time values.

**Patterns:** Ports and Adapters, Capability, Atomic Unit of Work, Policy Resolver, Trusted Query.

```csharp
using System;
using Organization.Contracts.Financial;
using Organization.Contracts.Security;
using Organization.Application.Interfaces.Security;

namespace Organization.Application.Interfaces.Financial;

public sealed record RequestCostBoundPolicyQuery(string Provider, string Model,
    string RequestedProcessingTier, string Currency);

public interface IRequestCostBoundPolicyResolver
{
    TrustedRequestCostBoundPolicy Resolve(RequestCostBoundPolicyQuery query);
}

public interface IBudgetReservationStore
{
    BudgetReservationResult TryReserve(BudgetReservationRequest request);
    bool RecordAuthorizationConsumption(BudgetReservationHandle owner,
        AuthorizationConsumptionEvidence evidence);
    DispatchAuthorizationResult AuthorizeFirstDispatch(BudgetReservationHandle owner);
    BudgetOperationResult ReleaseConfirmedNoDispatch(BudgetReservationHandle owner,
        string evidenceReference);
    BudgetOperationResult MarkUnresolved(Guid requestId, string reasonCode);
    BudgetSettlementResult Settle(BudgetSettlementEvidence evidence);
    BudgetReservationSnapshot? FindByRequestId(Guid requestId);
    BudgetAccountSnapshot GetSnapshot(string organizationId, string employeeId,
        BudgetPeriod period);
}

public interface IBudgetReservationService
{
    BudgetReservationResult Reserve(ProviderRequestAuthorization authorization,
        InputTokenBound inputBound, UsageExecutionContextSnapshot execution);
    bool BindAuthorizationToReservation(Guid requestId, BudgetReservationHandle owner);
    bool ConsumeAuthorization(Guid requestId, BudgetReservationHandle owner);
    DispatchAuthorizationResult AuthorizeFirstDispatch(BudgetReservationHandle owner);
    BudgetOperationResult ReleaseConfirmedNoDispatch(BudgetReservationHandle owner,
        string evidenceReference);
}

public interface ITrustedBudgetSettlementService
{
    BudgetSettlementResult SettleRecordedUsage(Guid requestId);
    BudgetOperationResult PreserveUnresolved(Guid requestId, string reasonCode);
}

public interface IBudgetProviderRequestAuthorizationContext
    : IProviderRequestAuthorizationContext
{
    bool TryBindReservation(Guid requestId, BudgetReservationHandle owner);
    bool TryConsume(Guid requestId, BudgetReservationHandle owner,
        out AuthorizationConsumptionEvidence? evidence);
}
```

### Lookup and settlement contract

`FindByRequestId(Guid)` is a narrowly scoped operation on the existing reservation store port, not a second repository/query framework. It rejects `Guid.Empty`; returns `null` only for unknown request; and returns defensive reservation evidence for active or terminal tombstones. Evidence includes original request/correlation, organization/employee, execution/assignment, agent, requested provider/model/tier, original UTC period, original budget policy approval/version, original monetary bound policy/input/result, accepted actual if any, dispute, incident and incident-resolution records. It never includes owner handle/token. Trusted Application composition alone can resolve it. It supports stream finalization after AsyncLocal disposal and settlement under a missing current-period policy. Settlement is possible only for a possible-dispatch reservation; no method can settle/release an undispatched hold or authorize a send.

### Authorization identity, consumption, and one-shot dispatch

Use existing `ProviderRequestAuthorization.RequestId` as the single immutable authorization-issuance identity: the existing runtime creates one request ID per provider send and scopes one authorization instance to it. Do not invent another authorization GUID. The extension adds methods while preserving existing interface methods. `TryBindReservation` requires the exact active current authorization, matching nonempty request ID and valid owner handle; binding is once-only. `TryConsume` obtains current time from the context's injected `TimeProvider`; it supplies no caller timestamp, returns evidence only for successful one-time consume, and validates `IssuedAt <= ConsumedAt < ExpiresAt`, same request/reservation/owner/provider/model/tier. Duplicate, mismatched, expired, revoked or consumed state denies.

Store records consumption only after successful context consumption. It validates reservation/request/owner/auth exact match and temporal order; an audit row alone is insufficient. Store and authorization state cannot be one distributed transaction: if store/audit write fails after auth consumption, no send and hold retained. `AuthorizeFirstDispatch` obtains its instant from store-injected `TimeProvider`, validates Reserved state, owner, successful matching consumption, `IssuedAt <= ConsumedAt <= dispatchAt < ExpiresAt`, and unsuspended org/employee, then atomically commits Reserved→Dispatched with audit.

Only the immediate direct return of the first successful `AuthorizeFirstDispatch` call within the same gate invocation can lead to exactly one terminal send. `MayTransmit` is a disposition predicate, not independent proof: callers must not cache, serialize, reconstruct, accept as input, replay or reuse a result; the gate must not retry transport under the consumed authorization. Every non-first disposition denies. Public DTO construction does not grant authorization; only trusted method call provenance does. The in-memory decision and external provider operation are not atomic; do not claim exactly-once delivery.

### Results

`BudgetReservationResult.Created` is true only for `Created` plus nonnull owner handle; duplicate/conflict/rejection never returns it. `BudgetOperationResult` duplicates may be accounting-idempotent but never grant dispatch. `BudgetSettlementResult.Settled` covers settled/known-zero/equivalent replay only. `Unknown`, estimated, missing, invalid, unsupported, or ambiguous actual remains unresolved and retains exposure. Actual > bound is recorded in full and suspends the entire organization and affected employee. Existing `IUsageRecorder`, `IFinancialUsageRecorder`, and `UsageCostAggregator` keep their existing responsibilities.

## Validation/test disposition

Every C# declaration above is defined once and belongs to the single authoritative contract set. No types are omitted. Constructors enforce shape and defensive-copy guarantees; trusted entry points repeat critical identity, period, authorization lifetime and policy checks. Main document 10 specifies deterministic tests for period boundaries, policy selection, approval timing, authorization and dispatch dispositions, accounting buckets, conflicts, snapshots, audit, rollover and store/gate races. New tests belong under included `tests/AgentEvaluationTests/Financial/`; do not change the existing `Budget/**` exclusion.

The contracts preserve all twenty financial invariants in the assignment: atomic org/employee updates; distinct settlement/current/carry/dispute; deduplicated disputed protection; immutable accepted actual; carry and settlement without new policy; cross-period suspension/resolution; unknown not zero; estimates never authority; no clamp; checked arithmetic; audit-before-send; no second ledger. No live provider execution, production inference, real allocation or durable persistence is authorized.