using System.Security.Cryptography;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Services.Financial;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;

namespace Organization.Infrastructure.Financial;

public sealed class InMemoryBudgetReservationStore : IBudgetReservationStore
{
    private readonly object _sync = new();
    private readonly ImmutableBudgetPolicyCollection _policies;
    private readonly TimeProvider _timeProvider;
    private readonly HashSet<BudgetStoreFailurePoint> _failurePoints;
    private StoreState _state = new();
    private DateTimeOffset? _financialTimeWatermarkUtc;
    private bool _failClosed;

    public InMemoryBudgetReservationStore(ImmutableBudgetPolicyCollection policies, TimeProvider? timeProvider = null)
        : this(policies, timeProvider, new HashSet<BudgetStoreFailurePoint>())
    {
    }

    internal InMemoryBudgetReservationStore(ImmutableBudgetPolicyCollection policies, TimeProvider? timeProvider,
        IReadOnlySet<BudgetStoreFailurePoint> failurePoints)
    {
        _policies = policies ?? throw new ArgumentNullException(nameof(policies));
        _timeProvider = timeProvider ?? TimeProvider.System;
        ArgumentNullException.ThrowIfNull(failurePoints);
        _failurePoints = new HashSet<BudgetStoreFailurePoint>(failurePoints);
    }

    public BudgetReservationResult TryReserve(BudgetReservationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_sync)
        {
            var clock = ObserveFinancialTime();
            var now = clock.EffectiveUtc;
            var requestId = request.Correlation?.RequestId ?? Guid.Empty;
            if (requestId != Guid.Empty && _state.Reservations.TryGetValue(requestId, out var existing))
            {
                var equivalent = IsEquivalentRequest(existing, request);
                var result = new BudgetReservationResult(
                    equivalent ? BudgetReservationDisposition.DuplicateRequest : BudgetReservationDisposition.Conflict,
                    null, existing.ReservationId, equivalent ? "Request identity already exists." : "Request identity conflicts with retained provenance.");
                return AppendExistingAudit(existing, now,
                    equivalent ? BudgetAuditEventKind.DuplicateOperation : BudgetAuditEventKind.OperationRejected,
                    equivalent ? "equivalent-request-replay" : "conflicting-request-replay", "request-replay", result);
            }

            if (clock.Regressed)
                return RejectReservation(request, now, BudgetReservationDisposition.OperationalFailure, "financial-clock-regression");
            if (_failClosed)
                return RejectReservation(request, now, BudgetReservationDisposition.OperationalFailure, "financial-control-fail-closed");
            if (!TryValidateRequest(request, now, out var canonicalPolicy, out var reason, out var missingPolicy))
                return RejectReservation(request, now, missingPolicy ? BudgetReservationDisposition.MissingPolicy : BudgetReservationDisposition.InvalidRequest, reason);
            var validatedCorrelation = request.Correlation;
            var monetaryBound = request.MonetaryBound;
            if (validatedCorrelation is null || monetaryBound is null)
                return RejectReservation(request, now, BudgetReservationDisposition.InvalidRequest, "request-provenance-missing");
            if (_state.OrganizationSuspended || _state.SuspendedEmployees.Contains(validatedCorrelation.EmployeeId))
                return RejectReservation(request, now, BudgetReservationDisposition.SuspendedScope, "spending-suspended");

            var currentPeriod = BudgetPeriod.FromUtc(now);
            try
            {
                if (ShouldFail(BudgetStoreFailurePoint.DuringAccountPreparation) ||
                    ShouldFail(BudgetStoreFailurePoint.DuringReservationAccountPreparation))
                    throw new OverflowException("Injected account preparation failure.");
                var orgExposure = CalculateExposure(validatedCorrelation.OrganizationId, null, currentPeriod, _state.Reservations.Values);
                var employeeExposure = CalculateExposure(validatedCorrelation.OrganizationId, validatedCorrelation.EmployeeId, currentPeriod, _state.Reservations.Values);
                var organizationAvailable = orgExposure.Available(canonicalPolicy!.OrganizationLimit);
                var employeeAvailable = employeeExposure.Available(canonicalPolicy.EmployeeAllocations[validatedCorrelation.EmployeeId]);
                if (monetaryBound.ConservativeBoundAmount > organizationAvailable ||
                    monetaryBound.ConservativeBoundAmount > employeeAvailable)
                    return RejectReservation(request, now, BudgetReservationDisposition.InsufficientCapacity, "insufficient-capacity");

                var reservationId = Guid.NewGuid();
                var ownerToken = NewOwnerToken();
                var admittedCorrelation = validatedCorrelation with { AdmittedAtUtc = now };
                var entry = new ReservationEntry(reservationId, ownerToken, admittedCorrelation, currentPeriod,
                    canonicalPolicy!, monetaryBound, BudgetReservationStatus.Reserved, null,
                    Array.Empty<ProviderDispatchObservation>(), null, Array.Empty<BudgetSettlementEvidence>(),
                    Array.Empty<SettlementConflictEvidence>(), Array.Empty<BudgetFinancialIncident>(),
                    Array.Empty<IncidentResolutionEvidence>(), null);
                var next = new StoreState(_state);
                next.Reservations.Add(requestId, entry);
                ValidateCandidateExposure(next, validatedCorrelation.OrganizationId, validatedCorrelation.EmployeeId, currentPeriod);
                if (ShouldFail(BudgetStoreFailurePoint.BeforeAuditPreparation) ||
                    ShouldFail(BudgetStoreFailurePoint.BeforeReservationAuditPreparation))
                    throw new InvalidOperationException("Injected reservation audit preparation failure.");
                next.Audit.Add(CreateAudit(entry, BudgetAuditEventKind.ReservationApproved, null,
                    BudgetReservationStatus.Reserved, now, "reservation-created", null, null, null));
                next.Audit[^1].EnsureValid();
                if (ShouldFail(BudgetStoreFailurePoint.BeforeReservationPublication))
                    throw new InvalidOperationException("Injected reservation publication failure.");
                _state = next;
                return new BudgetReservationResult(BudgetReservationDisposition.Created,
                    new BudgetReservationHandle(reservationId, ownerToken, requestId), reservationId, "Reservation created.");
            }
            catch (OverflowException)
            {
                return RejectReservation(request, now, BudgetReservationDisposition.OperationalFailure, "financial-arithmetic-overflow");
            }
            catch (InvalidOperationException)
            {
                return RejectReservation(request, now, BudgetReservationDisposition.OperationalFailure, "reservation-operation-failed");
            }
        }
    }

    public bool RecordAuthorizationConsumption(BudgetReservationHandle owner, AuthorizationConsumptionEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(evidence);
        lock (_sync)
        {
            var clock = ObserveFinancialTime();
            var now = clock.EffectiveUtc;
            if (!TryGetOwned(owner, out var entry))
            {
                if (_state.Reservations.TryGetValue(owner.RequestId, out var retained))
                    AppendExistingAudit(retained, now, BudgetAuditEventKind.AuthorizationConsumptionRejected,
                        "authorization-consumption-owner-invalid", "authorization-consumption-rejected", false);
                return false;
            }
            var validConsumption = TryValidateConsumption(entry, evidence, now, out var consumptionReason);
            if (clock.Regressed || _failClosed || !validConsumption ||
                entry.Status != BudgetReservationStatus.Reserved)
            {
                var rejectionReason = clock.Regressed ? "financial-clock-regression" : _failClosed
                    ? "financial-control-fail-closed" : entry.Status != BudgetReservationStatus.Reserved
                        ? "authorization-consumption-invalid-state" : consumptionReason;
                AppendExistingAudit(entry, now, BudgetAuditEventKind.AuthorizationConsumptionRejected,
                    rejectionReason, "authorization-consumption-rejected", false);
                return false;
            }
            if (entry.Consumption is not null)
            {
                var equivalent = entry.Consumption == NormalizeConsumption(evidence);
                AppendExistingAudit(entry, now,
                    equivalent ? BudgetAuditEventKind.DuplicateOperation : BudgetAuditEventKind.AuthorizationConsumptionRejected,
                    equivalent ? "authorization-consumption-replay" : "authorization-consumption-conflict",
                    "authorization-consumption", false);
                return false;
            }

            try
            {
                var next = new StoreState(_state);
                var updated = entry with { Consumption = NormalizeConsumption(evidence) };
                next.Reservations[entry.Correlation.RequestId] = updated;
                if (ShouldFail(BudgetStoreFailurePoint.BeforeAuditPreparation) ||
                    ShouldFail(BudgetStoreFailurePoint.BeforeConsumptionAuditPreparation))
                    throw new InvalidOperationException("Injected consumption audit preparation failure.");
                next.Audit.Add(CreateAudit(updated, BudgetAuditEventKind.AuthorizationConsumed,
                    BudgetReservationStatus.Reserved, BudgetReservationStatus.Reserved, now,
                    "Consumed", null, null, "authorization-consumption"));
                next.Audit[^1].EnsureValid();
                _state = next;
                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
    }

    public DispatchAuthorizationResult AuthorizeFirstDispatch(BudgetReservationHandle owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        owner.EnsureValid();
        lock (_sync)
        {
            var clock = ObserveFinancialTime();
            var now = clock.EffectiveUtc;
            if (!TryGetOwned(owner, out var entry))
            {
                _state.Reservations.TryGetValue(owner.RequestId, out var retained);
                return DispatchDenied(owner, now, DispatchDisposition.InvalidOwnership, retained, "owner-invalid");
            }
            if (clock.Regressed || _failClosed)
                return DispatchDenied(owner, now, DispatchDisposition.OperationalFailure, entry, "financial-control-fail-closed");
            if (entry.Status != BudgetReservationStatus.Reserved)
                return DispatchDenied(owner, now,
                    entry.Status == BudgetReservationStatus.Dispatched ? DispatchDisposition.AlreadyDispatched : DispatchDisposition.InvalidReservationState,
                    entry, "Reservation is not Reserved.");
            if (entry.Consumption is null)
                return DispatchDenied(owner, now, DispatchDisposition.AuthorizationNotConsumed, entry, "Authorization consumption is not committed.");
            if (!MatchesConsumption(entry, entry.Consumption))
                return DispatchDenied(owner, now, DispatchDisposition.AuthorizationMismatch, entry, "Authorization scope does not match reservation.");
            if (entry.Consumption.IssuedAtUtc > entry.Consumption.ConsumedAtUtc ||
                entry.Consumption.ConsumedAtUtc < entry.Correlation.AdmittedAtUtc.ToUniversalTime() ||
                entry.Consumption.ConsumedAtUtc > now || now >= entry.Consumption.ExpiresAtUtc)
                return DispatchDenied(owner, now, DispatchDisposition.AuthorizationExpired, entry, "Authorization is not valid at dispatch time.");
            if (_state.OrganizationSuspended || _state.SuspendedEmployees.Contains(entry.Correlation.EmployeeId))
                return DispatchDenied(owner, now, DispatchDisposition.SuspendedScope, entry, "Organization or employee spending is suspended.");

            try
            {
                var next = new StoreState(_state);
                var updated = entry with
                {
                    Status = BudgetReservationStatus.Dispatched,
                    DispatchAuthorizedAtUtc = now.ToUniversalTime()
                };
                next.Reservations[entry.Correlation.RequestId] = updated;
                if (ShouldFail(BudgetStoreFailurePoint.BeforeAuditPreparation) ||
                    ShouldFail(BudgetStoreFailurePoint.BeforeDispatchAuditPreparation))
                    throw new InvalidOperationException("Injected dispatch audit preparation failure.");
                next.Audit.Add(CreateAudit(updated, BudgetAuditEventKind.DispatchAuthorized,
                    BudgetReservationStatus.Reserved, BudgetReservationStatus.Dispatched, now,
                    "AuthorizedFirstDispatch", null, null, "authorization-consumption"));
                next.Audit[^1].EnsureValid();
                if (ShouldFail(BudgetStoreFailurePoint.BeforeDispatchPublication))
                    throw new InvalidOperationException("Injected dispatch publication failure.");
                _state = next;
                return new DispatchAuthorizationResult(DispatchDisposition.AuthorizedFirstDispatch,
                    entry.ReservationId, entry.Correlation.RequestId, now, null);
            }
            catch (InvalidOperationException ex)
            {
                return DispatchDenied(owner, now, DispatchDisposition.OperationalFailure, entry, ex.Message);
            }
        }
    }

    public BudgetOperationResult ReleaseConfirmedNoDispatch(BudgetReservationHandle owner, string evidenceReference)
    {
        ArgumentNullException.ThrowIfNull(owner);
        lock (_sync)
        {
            var clock = ObserveFinancialTime();
            var now = clock.EffectiveUtc;
            if (!TryGetOwned(owner, out var entry))
            {
                if (_state.Reservations.TryGetValue(owner.RequestId, out var retained))
                    return AppendExistingAudit(retained, now, BudgetAuditEventKind.OperationRejected,
                        "release-owner-invalid", "rejected-operation",
                        new BudgetOperationResult(BudgetOperationDisposition.InvalidOwnership, owner.RequestId,
                            retained.ReservationId, "Owner capability is invalid."));
                return new(BudgetOperationDisposition.InvalidOwnership, owner.RequestId, owner.ReservationId, "Owner capability is invalid.");
            }
            if (!IsSafeEvidenceReference(evidenceReference, owner.OwnerToken))
                return RecordOperationRejection(entry, now, "release-evidence-invalid", BudgetOperationDisposition.Rejected);
            if (entry.Status == BudgetReservationStatus.Released)
            {
                var prior = _state.Audit.LastOrDefault(x => x.RequestId == owner.RequestId &&
                    x.Kind == BudgetAuditEventKind.ConfirmedPreDispatchRelease);
                var equivalent = prior?.EvidenceReference == evidenceReference;
                return AppendExistingAudit(entry, now,
                    equivalent ? BudgetAuditEventKind.DuplicateOperation : BudgetAuditEventKind.OperationRejected,
                    equivalent ? "release-replay" : "release-evidence-conflict", "release-replay",
                    new BudgetOperationResult(equivalent ? BudgetOperationDisposition.Duplicate : BudgetOperationDisposition.InvalidState,
                        owner.RequestId, entry.ReservationId, equivalent ? "Already released." : "Release evidence conflicts with original operation."));
            }
            if (entry.Status != BudgetReservationStatus.Reserved)
                return RecordOperationRejection(entry, now, "Only a Reserved reservation can be released.", BudgetOperationDisposition.InvalidState);

            try
            {
                if (ShouldFail(BudgetStoreFailurePoint.BeforeReleasePreparation))
                    throw new InvalidOperationException("Injected release preparation failure.");
                var next = new StoreState(_state);
                var updated = entry with { Status = BudgetReservationStatus.Released };
                next.Reservations[owner.RequestId] = updated;
                ValidateCandidateExposure(next, entry.Correlation.OrganizationId, entry.Correlation.EmployeeId, BudgetPeriod.FromUtc(now));
                if (ShouldFail(BudgetStoreFailurePoint.BeforeAuditPreparation) ||
                    ShouldFail(BudgetStoreFailurePoint.BeforeReleaseAuditPreparation))
                    throw new InvalidOperationException("Injected release audit preparation failure.");
                next.Audit.Add(CreateAudit(updated, BudgetAuditEventKind.ConfirmedPreDispatchRelease,
                    BudgetReservationStatus.Reserved, BudgetReservationStatus.Released, now,
                    "Released", null, null, evidenceReference));
                next.Audit[^1].EnsureValid();
                _state = next;
                return new(BudgetOperationDisposition.Succeeded, owner.RequestId, owner.ReservationId, "Released with trusted no-dispatch evidence.");
            }
            catch (InvalidOperationException)
            {
                return new(BudgetOperationDisposition.OperationalFailure, owner.RequestId, owner.ReservationId,
                    "Release failed; original exposure remains retained.");
            }
        }
    }

    public BudgetOperationResult MarkUnresolved(Guid requestId, string reasonCode)
    {
        if (requestId == Guid.Empty) throw new ArgumentException("Request identity is required.", nameof(requestId));
        lock (_sync)
        {
            var clock = ObserveFinancialTime();
            var now = clock.EffectiveUtc;
            if (!_state.Reservations.TryGetValue(requestId, out var entry))
            {
                var unknown = new BudgetOperationResult(BudgetOperationDisposition.Rejected, requestId, null,
                    "Unknown request identity.");
                return AppendUncorrelatedAudit(requestId, now, "unresolved-unknown-request") ? unknown :
                    unknown with { Disposition = BudgetOperationDisposition.OperationalFailure,
                        Reason = "Rejection audit preparation failed; no financial state changed." };
            }
            if (!IsAllowedUnresolvedReasonCode(reasonCode))
                return RecordOperationRejection(entry, now, "unresolved-reason-code-invalid", BudgetOperationDisposition.Rejected);
            if (entry.Status == BudgetReservationStatus.Unresolved)
                return AppendExistingAudit(entry, now, BudgetAuditEventKind.DuplicateOperation,
                    "unresolved-replay", "unresolved-classification", new BudgetOperationResult(BudgetOperationDisposition.Duplicate, requestId, entry.ReservationId, "Already unresolved."));
            if (entry.Status != BudgetReservationStatus.Dispatched)
                return RecordOperationRejection(entry, now, "unresolved-invalid-state", BudgetOperationDisposition.InvalidState);

            try
            {
                var next = new StoreState(_state);
                var updated = entry with { Status = BudgetReservationStatus.Unresolved };
                next.Reservations[requestId] = updated;
                if (ShouldFail(BudgetStoreFailurePoint.BeforeAuditPreparation) ||
                    ShouldFail(BudgetStoreFailurePoint.BeforeUnresolvedAuditPreparation))
                    throw new InvalidOperationException("Injected unresolved audit preparation failure.");
                next.Audit.Add(CreateAudit(updated, BudgetAuditEventKind.UnresolvedExposure,
                    BudgetReservationStatus.Dispatched, BudgetReservationStatus.Unresolved, now,
                    reasonCode, null, null, "unresolved-classification"));
                next.Audit[^1].EnsureValid();
                _state = next;
                return new(BudgetOperationDisposition.Succeeded, requestId, entry.ReservationId, "Possible-dispatch exposure retained.");
            }
            catch (InvalidOperationException ex)
            {
                return new(BudgetOperationDisposition.OperationalFailure, requestId, entry.ReservationId, ex.Message);
            }
        }
    }

    public BudgetSettlementResult Settle(BudgetSettlementEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(evidence.OriginalUsageRecord);
        ArgumentNullException.ThrowIfNull(evidence.ActualRecord);
        lock (_sync)
        {
            var clock = ObserveFinancialTime();
            var now = clock.EffectiveUtc;
            if (evidence.RequestId == Guid.Empty || !_state.Reservations.TryGetValue(evidence.RequestId, out var entry))
                return SettlementRejected(evidence.RequestId, evidence.ReservationId, null, now, "settlement-identity-mismatch");
            if (entry.ReservationId != evidence.ReservationId)
                return SettlementRejected(evidence.RequestId, entry.ReservationId, entry, now, "settlement-identity-mismatch");
            if (entry.Status is not (BudgetReservationStatus.Dispatched or BudgetReservationStatus.Unresolved or BudgetReservationStatus.Settled))
                return SettlementRejected(evidence.RequestId, entry.ReservationId, entry, now, "settlement-invalid-lifecycle");
            if (!IsSafeEvidenceReference(evidence.EvidenceReference, entry.OwnerToken))
                return SettlementRejected(evidence.RequestId, entry.ReservationId, entry, now, "settlement-evidence-reference-invalid");
            if (!MatchesSettlementCorrelation(entry, evidence, now, out var correlationReason))
                return SettlementRejected(evidence.RequestId, entry.ReservationId, entry, now, correlationReason);

            if (entry.AcceptedActual is not null)
            {
                if (entry.AcceptedActual.ActualRecord.IsFinanciallyEquivalentTo(evidence.ActualRecord))
                {
                    if (!ValidateSettlementEvidence(entry, evidence, now, out var duplicateReason))
                        return SettlementRejected(evidence.RequestId, entry.ReservationId, entry, now, duplicateReason);
                    var duplicate = new BudgetSettlementResult(BudgetSettlementDisposition.IdenticalDuplicate,
                        evidence.RequestId, entry.ReservationId, entry.AcceptedActual.AuthoritativeTotal,
                        GetDisputeProtection(entry), entry.Incidents.FirstOrDefault()?.IncidentId,
                        "Equivalent accepted settlement already exists.");
                    return AppendExistingAudit(entry, now, BudgetAuditEventKind.DuplicateOperation,
                        "accepted-settlement-replay", "accepted-settlement-replay", duplicate);
                }
                return CommitConflict(entry, evidence, now, ValidateSettlementEvidence(entry, evidence, now, out _));
            }
            if (entry.Conflicts.Any(x => x.ConflictingActualRecord?.IsFinanciallyEquivalentTo(evidence.ActualRecord) == true))
                return CommitConflict(entry, evidence, now, ValidateSettlementEvidence(entry, evidence, now, out _));
            if (entry.Conflicts.Count > 0 || entry.UnacceptedEvidence.Any(x =>
                !x.ActualRecord.IsFinanciallyEquivalentTo(evidence.ActualRecord)))
                return CommitConflict(entry, evidence, now, ValidateSettlementEvidence(entry, evidence, now, out _));

            if (!ValidateSettlementEvidence(entry, evidence, now, out var evidenceReason))
            {
                if (entry.Status is BudgetReservationStatus.Dispatched or BudgetReservationStatus.Unresolved)
                    return CommitUnresolvedSettlement(entry, evidence, now, evidenceReason);
                return SettlementRejected(evidence.RequestId, entry.ReservationId, entry, now, evidenceReason);
            }

            try
            {
                if (ShouldFail(BudgetStoreFailurePoint.DuringSettlementPreparation))
                    throw new OverflowException("Injected settlement preparation arithmetic failure.");
                var next = new StoreState(_state);
                var accepted = evidence with { CalculatedAtUtc = evidence.CalculatedAtUtc.ToUniversalTime() };
                var updated = entry with
                {
                    Status = BudgetReservationStatus.Settled,
                    AcceptedActual = accepted,
                    UnacceptedEvidence = Array.Empty<BudgetSettlementEvidence>()
                };
                next.Reservations[evidence.RequestId] = updated;
                var settlementReason = evidence.ActualRecord.Status == UsageCostStatus.KnownZero ? "KnownZero" : "Settled";
                next.Audit.Add(CreateAudit(updated, BudgetAuditEventKind.ActualSettlement, entry.Status,
                    BudgetReservationStatus.Settled, now, settlementReason, evidence.AuthoritativeTotal, null, evidence.EvidenceReference));

                var overBound = evidence.AuthoritativeTotal > entry.MonetaryBound.ConservativeBoundAmount;
                BudgetFinancialIncident? overBoundIncident = null;
                if (overBound)
                {
                    overBoundIncident = CreateIncident(updated, now, "OverBound", evidence.EvidenceReference);
                    updated = updated with { Incidents = updated.Incidents.Append(overBoundIncident).ToArray() };
                    next.Reservations[evidence.RequestId] = updated;
                    next.OrganizationSuspended = true;
                    next.SuspendedEmployees.Add(entry.Correlation.EmployeeId);
                    next.Audit.Add(CreateAudit(updated, BudgetAuditEventKind.FinancialIncident,
                        BudgetReservationStatus.Settled, BudgetReservationStatus.Settled, now,
                        "OverBoundIncident", evidence.AuthoritativeTotal, overBoundIncident.IncidentId, evidence.EvidenceReference));
                    next.Audit.Add(CreateAudit(updated, BudgetAuditEventKind.SpendingSuspended,
                        BudgetReservationStatus.Settled, BudgetReservationStatus.Settled, now,
                        "SpendingSuspended", evidence.AuthoritativeTotal, overBoundIncident.IncidentId, evidence.EvidenceReference));
                }
                ValidateCandidateExposure(next, entry.Correlation.OrganizationId, entry.Correlation.EmployeeId, entry.OriginalPeriod);
                ValidateCandidateExposure(next, entry.Correlation.OrganizationId, entry.Correlation.EmployeeId, BudgetPeriod.FromUtc(now));
                if (ShouldFail(BudgetStoreFailurePoint.BeforeAuditPreparation) ||
                    ShouldFail(BudgetStoreFailurePoint.BeforeSettlementAuditPreparation))
                    throw new InvalidOperationException("Injected settlement audit preparation failure.");
                foreach (var auditEvent in next.Audit.Skip(_state.Audit.Count)) auditEvent.EnsureValid();
                if (ShouldFail(BudgetStoreFailurePoint.BeforeSettlementPublication))
                    throw new InvalidOperationException("Injected settlement publication failure.");
                _state = next;
                return new(overBound ? BudgetSettlementDisposition.OverBoundIncident :
                        evidence.ActualRecord.Status == UsageCostStatus.KnownZero ? BudgetSettlementDisposition.KnownZero : BudgetSettlementDisposition.Settled,
                    evidence.RequestId, entry.ReservationId, evidence.AuthoritativeTotal, GetDisputeProtection(updated),
                    overBoundIncident?.IncidentId,
                    overBound ? "Full actual expenditure posted; correlated incident and suspensions committed." : "Actual expenditure posted to original period.");
            }
            catch (OverflowException)
            {
                var protection = ProtectAfterCriticalFailure(entry, now, evidence.EvidenceReference,
                    "Settlement posting failed.", evidence);
                return new(BudgetSettlementDisposition.OperationalFailure, evidence.RequestId, entry.ReservationId,
                    null, GetDisputeProtection(entry), null, $"Settlement arithmetic overflowed. {protection}");
            }
            catch (InvalidOperationException ex)
            {
                var protection = ProtectAfterCriticalFailure(entry, now, evidence.EvidenceReference,
                    "Settlement posting failed.", evidence);
                return new(BudgetSettlementDisposition.OperationalFailure, evidence.RequestId, entry.ReservationId,
                    null, GetDisputeProtection(entry), null, $"{ex.Message} {protection}");
            }
        }
    }

    public BudgetReservationSnapshot? FindByRequestId(Guid requestId)
    {
        if (requestId == Guid.Empty) throw new ArgumentException("Request identity is required.", nameof(requestId));
        lock (_sync)
        {
            var clock = ObserveFinancialTime();
            if (!_state.Reservations.TryGetValue(requestId, out var entry)) return null;
            if (ShouldFail(BudgetStoreFailurePoint.BeforeSnapshotConstruction))
                throw new InvalidOperationException("Injected reservation snapshot construction failure.");
            var period = BudgetPeriod.FromUtc(clock.WatermarkUtc);
            if (period.CompareTo(entry.OriginalPeriod) < 0) period = entry.OriginalPeriod;
            try
            {
                return CreateReservationSnapshot(entry, period, clock.WallClockUtc, clock.WatermarkUtc);
            }
            catch (OverflowException ex)
            {
                throw new InvalidOperationException("Reservation snapshot accounting overflowed.", ex);
            }
        }
    }

    public BudgetAccountSnapshot GetSnapshot(string organizationId, string employeeId, BudgetPeriod period)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(organizationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(employeeId);
        period.EnsureValid();
        lock (_sync)
        {
            var clock = ObserveFinancialTime();
            if (ShouldFail(BudgetStoreFailurePoint.BeforeSnapshotConstruction))
                throw new InvalidOperationException("Injected account snapshot construction failure.");
            if (!StringComparer.Ordinal.Equals(organizationId, _policies.TrustedOrganizationId) ||
                !_policies.IdentityMapping.EmployeeIds.Contains(employeeId))
                throw new ArgumentException("Unknown organization or employee identity.");
            if (!_policies.TryGetPolicy(period, out var policy))
                throw new InvalidOperationException("No approved policy exists for the requested snapshot period.");
            try
            {
                var all = _state.Reservations.Values.ToArray();
                var orgExposure = CalculateExposure(organizationId, null, period, all);
                var employeeExposure = CalculateExposure(organizationId, employeeId, period, all);
                var relevant = all.Where(x => StringComparer.Ordinal.Equals(x.Correlation.OrganizationId, organizationId) &&
                    (StringComparer.Ordinal.Equals(x.Correlation.EmployeeId, employeeId) || employeeId is null)).ToArray();
                var snapshots = relevant.Select(x => CreateReservationSnapshot(x, period, clock.WallClockUtc, clock.WatermarkUtc)).ToArray();
                var disputes = relevant.Where(x => x.OriginalPeriod.CompareTo(period) <= 0)
                    .SelectMany(x => x.Conflicts).ToArray();
                var incidents = all.Where(x => StringComparer.Ordinal.Equals(x.Correlation.OrganizationId, organizationId))
                    .SelectMany(x => x.Incidents).DistinctBy(x => x.IncidentId).ToArray();
                var resolutions = all.Where(x => StringComparer.Ordinal.Equals(x.Correlation.OrganizationId, organizationId))
                    .SelectMany(x => x.Resolutions).DistinctBy(x => x.ResolutionIdentity).ToArray();
                var audit = _state.Audit.Where(x => StringComparer.Ordinal.Equals(x.OrganizationId, organizationId) &&
                    (StringComparer.Ordinal.Equals(x.EmployeeId, employeeId) || x.EmployeeId is null)).ToArray();
                return new BudgetAccountSnapshot(organizationId, employeeId, period, "USD",
                    policy.OrganizationLimit, orgExposure, _state.OrganizationSuspended,
                    policy.EmployeeAllocations[employeeId], employeeExposure, _state.SuspendedEmployees.Contains(employeeId),
                    snapshots, disputes, incidents, audit, resolutions,
                    clock.WallClockUtc, clock.WatermarkUtc, _failClosed);
            }
            catch (OverflowException ex)
            {
                throw new InvalidOperationException("Account snapshot accounting overflowed.", ex);
            }
        }
    }

    private bool TryValidateRequest(BudgetReservationRequest request, DateTimeOffset now,
        out BudgetPolicyApprovalProvenance? canonicalPolicy, out string reason, out bool missingPolicy)
    {
        canonicalPolicy = null;
        missingPolicy = false;
        var correlation = request.Correlation;
        if (correlation is null || request.BudgetPolicy is null || request.MonetaryBound is null)
        {
            reason = "Reservation provenance is incomplete.";
            return false;
        }
        try { request.Period.EnsureValid(); }
        catch (InvalidOperationException) { reason = "Accounting period is invalid."; return false; }
        if (correlation.RequestId == Guid.Empty || string.IsNullOrWhiteSpace(correlation.OrganizationId) ||
            string.IsNullOrWhiteSpace(correlation.EmployeeId) || string.IsNullOrWhiteSpace(correlation.RegisteredAgentKey) ||
            string.IsNullOrWhiteSpace(correlation.Provider) || string.IsNullOrWhiteSpace(correlation.RequestedModel) ||
            string.IsNullOrWhiteSpace(correlation.RequestedProcessingTier) || correlation.RequestOccurredAtUtc == default ||
            correlation.AdmittedAtUtc == default || !StringComparer.Ordinal.Equals(correlation.Currency, "USD") ||
            !StringComparer.Ordinal.Equals(correlation.OrganizationId, _policies.TrustedOrganizationId) ||
            !_policies.IdentityMapping.TryResolveEmployeeId(correlation.RegisteredAgentKey, out var mappedEmployee) ||
            !StringComparer.Ordinal.Equals(mappedEmployee, correlation.EmployeeId))
        {
            reason = "Request identity, currency, or trusted mapping is invalid.";
            return false;
        }
        var period = BudgetPeriod.FromUtc(now);
        if (request.Period != period)
        {
            reason = "Reservation period does not match the internally obtained UTC admission period.";
            return false;
        }
        if (request.AdmissionAtUtc == default || correlation.RequestOccurredAtUtc.ToUniversalTime() > now ||
            correlation.AdmittedAtUtc.ToUniversalTime() > now || request.AdmissionAtUtc.ToUniversalTime() > now ||
            correlation.AdmittedAtUtc.ToUniversalTime() != request.AdmissionAtUtc.ToUniversalTime() ||
            correlation.RequestOccurredAtUtc.ToUniversalTime() > correlation.AdmittedAtUtc.ToUniversalTime())
        {
            reason = "Supplied request timestamps are future-dated or inconsistent.";
            return false;
        }
        try { canonicalPolicy = _policies.ResolveForAdmission(correlation.OrganizationId, period, now); }
        catch (InvalidOperationException ex)
        {
            missingPolicy = ex.Message.Contains("No approved policy", StringComparison.Ordinal);
            reason = ex.Message;
            return false;
        }
        catch (ArgumentException ex) { reason = ex.Message; return false; }
        if (!canonicalPolicy!.IsSynthetic || !SamePolicy(canonicalPolicy, request.BudgetPolicy))
        {
            reason = "budget-policy-provenance-mismatch";
            return false;
        }
        if (!ValidateBound(request.MonetaryBound, correlation, now, out reason)) return false;
        reason = string.Empty;
        return true;
    }

    private static bool ValidateBound(MonetaryBoundProvenance bound, PreDispatchCorrelation correlation,
        DateTimeOffset now, out string reason)
    {
        const long maximumSupportedTokens = 1_000_000_000;
        const int maximumSupportedAttempts = 100;
        const decimal maximumSupportedRate = 1_000_000m;
        var policy = bound.Policy;
        var input = bound.CalculationInput;
        var result = bound.CalculationResult;
        if (policy is null || input is null || result is null || bound.VerifiedInputAssessment is null ||
            policy.PolicyId == Guid.Empty || string.IsNullOrWhiteSpace(policy.Provider) ||
            string.IsNullOrWhiteSpace(policy.Model) || string.IsNullOrWhiteSpace(policy.RequestedProcessingTier) ||
            policy.Currency != "USD" || policy.MaximumSupportedInputTokens is <= 0 or > maximumSupportedTokens ||
            policy.MaximumSupportedOutputTokens is <= 0 or > maximumSupportedTokens ||
            policy.MaximumSupportedAttempts is <= 0 or > maximumSupportedAttempts ||
            !IsSupportedRate(policy.MaximumInputPricePerMillionTokens, maximumSupportedRate) ||
            !IsSupportedRate(policy.MaximumOutputPricePerMillionTokens, maximumSupportedRate) ||
            !IsSupportedRate(policy.MaximumAdditionalCostPerAttempt, maximumSupportedRate) ||
            !policy.BillingCoverageVerified || policy.EffectiveFrom == default || policy.ExpiresAt <= policy.EffectiveFrom ||
            string.IsNullOrWhiteSpace(policy.ApprovalReference) ||
            input.RequestId != correlation.RequestId || result.RequestId != correlation.RequestId ||
            result.PolicyId != policy.PolicyId || result.Status != RequestCostBoundStatus.Bounded ||
            !result.IsBounded || result.Reason is not null || result.Currency != "USD" ||
            input.Provider != policy.Provider || input.Model != policy.Model ||
            input.RequestedProcessingTier != policy.RequestedProcessingTier ||
            !StringComparer.OrdinalIgnoreCase.Equals(policy.Provider, correlation.Provider) ||
            policy.Model != correlation.RequestedModel || policy.RequestedProcessingTier != correlation.RequestedProcessingTier ||
            input.MaximumInputTokens != bound.VerifiedInputAssessment.MaximumInputTokens ||
            !bound.VerifiedInputAssessment.IsVerified || !input.InputLimitVerified ||
            !input.OutputLimitVerified || !input.AttemptLimitVerified ||
            input.MaximumOutputTokens != bound.EnforcedMaximumOutputTokens ||
            input.MaximumAttempts != bound.VerifiedMaximumAttempts ||
            input.MaximumInputTokens is not > 0 or > maximumSupportedTokens ||
            bound.EnforcedMaximumOutputTokens is <= 0 or > maximumSupportedTokens ||
            bound.VerifiedMaximumAttempts is <= 0 or > maximumSupportedAttempts ||
            input.MaximumInputTokens > policy.MaximumSupportedInputTokens ||
            bound.EnforcedMaximumOutputTokens > policy.MaximumSupportedOutputTokens ||
            bound.VerifiedMaximumAttempts > policy.MaximumSupportedAttempts ||
            input.RequestedAt == default || input.RequestedAt.ToUniversalTime() < correlation.RequestOccurredAtUtc.ToUniversalTime() ||
            input.RequestedAt.ToUniversalTime() < policy.EffectiveFrom.ToUniversalTime() ||
            input.RequestedAt.ToUniversalTime() >= policy.ExpiresAt.ToUniversalTime() ||
            input.RequestedAt.ToUniversalTime() > now || now < policy.EffectiveFrom.ToUniversalTime() ||
            now >= policy.ExpiresAt.ToUniversalTime() ||
            string.IsNullOrWhiteSpace(bound.PolicyEvidenceIdentity) || string.IsNullOrWhiteSpace(bound.CoverageEvidenceReference) ||
            bound.ConservativeBoundAmount <= 0m || result.MaximumInputCost is null || result.MaximumOutputCost is null ||
            result.MaximumAdditionalCost is null || result.MaximumTotalCost is null ||
            result.MaximumInputCost < 0m || result.MaximumOutputCost < 0m ||
            result.MaximumAdditionalCost < 0m || result.MaximumTotalCost <= 0m)
        {
            reason = "bound-provenance-invalid";
            return false;
        }
        try
        {
            var componentTotal = checked(result.MaximumInputCost.Value + result.MaximumOutputCost.Value +
                result.MaximumAdditionalCost.Value);
            if (componentTotal != result.MaximumTotalCost.Value || bound.ConservativeBoundAmount != result.MaximumTotalCost.Value)
            {
                reason = "bound-total-inconsistent";
                return false;
            }
        }
        catch (OverflowException)
        {
            reason = "bound-component-overflow";
            return false;
        }
        reason = string.Empty;
        return true;
    }

    private static bool IsSupportedRate(decimal value, decimal maximum) =>
        value >= 0m && value <= maximum && decimal.Round(value, 6) == value;

    private static bool SamePolicy(BudgetPolicyApprovalProvenance canonical, BudgetPolicyApprovalProvenance supplied)
    {
        return canonical.PolicyId == supplied.PolicyId && canonical.Period == supplied.Period &&
            canonical.OrganizationId == supplied.OrganizationId && canonical.Currency == supplied.Currency &&
            canonical.OrganizationLimit == supplied.OrganizationLimit &&
            canonical.PolicyEvidenceIdentity == supplied.PolicyEvidenceIdentity &&
            canonical.ApprovalAuthorityIdentity == supplied.ApprovalAuthorityIdentity &&
            canonical.ApprovalReference == supplied.ApprovalReference &&
            canonical.ApprovedAtUtc.ToUniversalTime() == supplied.ApprovedAtUtc.ToUniversalTime() &&
            canonical.EffectiveFromUtc.ToUniversalTime() == supplied.EffectiveFromUtc.ToUniversalTime() &&
            canonical.EffectiveUntilUtc.ToUniversalTime() == supplied.EffectiveUntilUtc.ToUniversalTime() &&
            canonical.TrustedConfigurationEvidenceReference == supplied.TrustedConfigurationEvidenceReference &&
            canonical.IsSynthetic == supplied.IsSynthetic && canonical.ProductionAuthorized == supplied.ProductionAuthorized &&
            supplied.EmployeeAllocations is not null && canonical.EmployeeAllocations.Count == supplied.EmployeeAllocations.Count &&
            canonical.EmployeeAllocations.All(x => supplied.EmployeeAllocations.TryGetValue(x.Key, out var value) && value == x.Value);
    }

    private static bool TryValidateConsumption(ReservationEntry entry, AuthorizationConsumptionEvidence evidence,
        DateTimeOffset now, out string reason)
    {
        try { evidence.EnsureValid(); }
        catch (InvalidOperationException) { reason = "authorization-consumption-malformed"; return false; }
        if (evidence.RequestId != entry.Correlation.RequestId || evidence.ReservationId != entry.ReservationId ||
            evidence.AgentName != entry.Correlation.RegisteredAgentKey || evidence.Provider != entry.Correlation.Provider ||
            evidence.Model != entry.Correlation.RequestedModel || evidence.ProcessingTier != entry.Correlation.RequestedProcessingTier)
        {
            reason = "authorization-consumption-scope-mismatch";
            return false;
        }
        if (evidence.IssuedAtUtc.ToUniversalTime() > evidence.ConsumedAtUtc.ToUniversalTime())
        {
            reason = "authorization-consumption-before-issuance";
            return false;
        }
        if (entry.Correlation.AdmittedAtUtc.ToUniversalTime() > evidence.ConsumedAtUtc.ToUniversalTime())
        {
            reason = "authorization-consumption-before-reservation";
            return false;
        }
        if (evidence.ConsumedAtUtc.ToUniversalTime() > now)
        {
            reason = "authorization-consumption-future-dated";
            return false;
        }
        if (evidence.ConsumedAtUtc.ToUniversalTime() >= evidence.ExpiresAtUtc.ToUniversalTime() ||
            now >= evidence.ExpiresAtUtc.ToUniversalTime())
        {
            reason = "authorization-consumption-expired";
            return false;
        }
        reason = string.Empty;
        return true;
    }

    private static AuthorizationConsumptionEvidence NormalizeConsumption(AuthorizationConsumptionEvidence evidence) => evidence with
    {
        IssuedAtUtc = evidence.IssuedAtUtc.ToUniversalTime(),
        ExpiresAtUtc = evidence.ExpiresAtUtc.ToUniversalTime(),
        ConsumedAtUtc = evidence.ConsumedAtUtc.ToUniversalTime()
    };

    private static bool MatchesConsumption(ReservationEntry entry, AuthorizationConsumptionEvidence evidence) =>
        evidence.RequestId == entry.Correlation.RequestId && evidence.ReservationId == entry.ReservationId &&
        evidence.AgentName == entry.Correlation.RegisteredAgentKey && evidence.Provider == entry.Correlation.Provider &&
        evidence.Model == entry.Correlation.RequestedModel && evidence.ProcessingTier == entry.Correlation.RequestedProcessingTier;

    private bool MatchesSettlementCorrelation(ReservationEntry entry, BudgetSettlementEvidence evidence,
        DateTimeOffset effectiveNowUtc, out string reason)
    {
        var usage = evidence.OriginalUsageRecord;
        var actual = evidence.ActualRecord;
        var requestedRegion = entry.Correlation.RequestedRegion;
        if (evidence.RequestId != entry.Correlation.RequestId || evidence.ReservationId != entry.ReservationId ||
            usage.RequestId != entry.Correlation.RequestId || actual.RequestId != entry.Correlation.RequestId ||
            usage.ExecutionId != entry.Correlation.ExecutionId || actual.ExecutionId != entry.Correlation.ExecutionId ||
            usage.AssignmentId != entry.Correlation.AssignmentId || actual.AssignmentId != entry.Correlation.AssignmentId ||
            usage.AgentName != entry.Correlation.RegisteredAgentKey || actual.AgentName != entry.Correlation.RegisteredAgentKey ||
            usage.Provider != entry.Correlation.Provider || actual.Provider != entry.Correlation.Provider ||
            usage.RequestedModel != entry.Correlation.RequestedModel || actual.RequestedModel != entry.Correlation.RequestedModel ||
            usage.RequestedProcessingTier != entry.Correlation.RequestedProcessingTier ||
            actual.RequestedProcessingTier != entry.Correlation.RequestedProcessingTier ||
            usage.EmployeeIdentity != entry.Correlation.EmployeeId || usage.OrganizationIdentity != entry.Correlation.OrganizationId ||
            actual.EmployeeIdentity != entry.Correlation.EmployeeId || actual.OrganizationIdentity != entry.Correlation.OrganizationId ||
            usage.StartedAt.ToUniversalTime() != entry.Correlation.RequestOccurredAtUtc.ToUniversalTime() ||
            usage.StartedAt == default || usage.CompletedAt == default || usage.CompletedAt < usage.StartedAt ||
            usage.Duration < TimeSpan.Zero || actual.CalculatedAt == default || actual.CalculatedAt < usage.CompletedAt ||
            actual.CalculatedAt.ToUniversalTime() > effectiveNowUtc || entry.DispatchAuthorizedAtUtc is not { } dispatchAuthorizedAt ||
            entry.Consumption is null || entry.Correlation.AdmittedAtUtc.ToUniversalTime() > entry.Consumption.ConsumedAtUtc.ToUniversalTime() ||
            entry.Consumption.ConsumedAtUtc.ToUniversalTime() > dispatchAuthorizedAt ||
            dispatchAuthorizedAt > usage.CompletedAt.ToUniversalTime() ||
            (requestedRegion is not null && (string.IsNullOrWhiteSpace(usage.PricingRegion) ||
                !StringComparer.Ordinal.Equals(requestedRegion, usage.PricingRegion))) ||
            (requestedRegion is not null && !StringComparer.Ordinal.Equals(requestedRegion, actual.PricingRegion)) ||
            !StringComparer.Ordinal.Equals(usage.PricingRegion, actual.PricingRegion) ||
            !StringComparer.Ordinal.Equals(usage.Currency, "USD") ||
            !FinancialUsageCostRecordValidator.MatchesUsage(usage, actual, out _) ||
            !FinancialUsageCostRecordValidator.TryValidate(actual, out _))
        {
            reason = "settlement-correlation-or-chronology-invalid";
            return false;
        }
        if (entry.Consumption is { } consumption &&
            consumption.ConsumedAtUtc.ToUniversalTime() > usage.CompletedAt.ToUniversalTime())
        {
            reason = "settlement-predates-authorization-lifecycle";
            return false;
        }
        reason = string.Empty;
        return true;
    }

    private bool ValidateSettlementEvidence(ReservationEntry entry, BudgetSettlementEvidence evidence,
        DateTimeOffset now, out string reason)
    {
        var actual = evidence.ActualRecord;
        if (!MatchesSettlementCorrelation(entry, evidence, now, out reason)) return false;
        if (!IsSafeEvidenceReference(evidence.EvidenceReference) || string.IsNullOrWhiteSpace(evidence.PricingSnapshotIdentity) ||
            evidence.CalculatedAtUtc == default || evidence.CalculatedAtUtc.ToUniversalTime() < evidence.OriginalUsageRecord.CompletedAt.ToUniversalTime() ||
            evidence.CalculatedAtUtc.ToUniversalTime() > now || evidence.Currency != "USD" || actual.Currency != evidence.Currency || actual.PricingId is null ||
            !StringComparer.OrdinalIgnoreCase.Equals(evidence.PricingSnapshotIdentity, actual.PricingId.Value.ToString("D")) ||
            !StringComparer.Ordinal.Equals(evidence.ValidatedFinancialStatus, actual.Status.ToString()) ||
            evidence.CalculatedAtUtc.ToUniversalTime() != actual.CalculatedAt.ToUniversalTime())
        {
            reason = "Settlement evidence omits or contradicts financial calculation provenance.";
            return false;
        }
        if (actual.Status is not (UsageCostStatus.Calculated or UsageCostStatus.KnownZero))
        {
            reason = "Unknown, estimated, or unsupported usage is not authoritative settlement.";
            return false;
        }
        if (actual.TotalCost is null || actual.TotalCost.Value != evidence.AuthoritativeTotal ||
            (actual.Status == UsageCostStatus.KnownZero && evidence.AuthoritativeTotal != 0m) ||
            (actual.Status == UsageCostStatus.Calculated && evidence.AuthoritativeTotal <= 0m))
        {
            reason = "Actual status and authoritative amount are inconsistent.";
            return false;
        }
        reason = string.Empty;
        return true;
    }

    private BudgetSettlementResult CommitUnresolvedSettlement(ReservationEntry entry, BudgetSettlementEvidence evidence,
        DateTimeOffset now, string reason)
    {
        if (entry.Status == BudgetReservationStatus.Settled)
            return CommitConflict(entry, evidence, now, ValidateSettlementEvidence(entry, evidence, now, out _));
        try
        {
            var next = new StoreState(_state);
            var updated = entry with { Status = BudgetReservationStatus.Unresolved };
            next.Reservations[entry.Correlation.RequestId] = updated;
            next.Audit.Add(CreateAudit(updated, BudgetAuditEventKind.UnresolvedExposure, entry.Status,
                BudgetReservationStatus.Unresolved, now, "Unknown or unqualified actual; exposure retained.", null, null,
                IsSafeEvidenceReference(evidence.EvidenceReference) ? evidence.EvidenceReference : "unresolved-evidence-unavailable"));
            next.Audit[^1].EnsureValid();
            _state = next;
            return new(BudgetSettlementDisposition.Unresolved, entry.Correlation.RequestId, entry.ReservationId,
                null, GetDisputeProtection(entry), null, reason);
        }
        catch (InvalidOperationException ex)
        {
            return new(BudgetSettlementDisposition.OperationalFailure, entry.Correlation.RequestId, entry.ReservationId,
                null, GetDisputeProtection(entry), null, ex.Message);
        }
    }

    private BudgetSettlementResult CommitConflict(ReservationEntry entry, BudgetSettlementEvidence evidence,
        DateTimeOffset now, bool candidateQualifies)
    {
        var reference = string.IsNullOrWhiteSpace(evidence.EvidenceReference) ? "conflicting-evidence" : evidence.EvidenceReference;
        var priorConflict = entry.Conflicts.FirstOrDefault(x =>
            x.ConflictingActualRecord?.IsFinanciallyEquivalentTo(evidence.ActualRecord) == true);
        if (priorConflict is not null)
        {
            if (candidateQualifies && priorConflict.QualifyingEvidence is null)
                return CommitConflictQualificationUpgrade(entry, priorConflict, evidence, now);
            var replay = new BudgetSettlementResult(BudgetSettlementDisposition.EquivalentConflictReplay,
                evidence.RequestId, entry.ReservationId, entry.AcceptedActual?.AuthoritativeTotal,
                GetDisputeProtection(entry), priorConflict.IncidentId,
                "Equivalent conflict evidence was already retained without a qualification change.");
            return AppendExistingAudit(entry, now, BudgetAuditEventKind.DuplicateOperation,
                "equivalent-conflict-replay", "conflict-replay", replay);
        }
        try
        {
            if (ShouldFail(BudgetStoreFailurePoint.DuringConflictPreparation))
                throw new InvalidOperationException("Injected dispute and incident preparation failure.");

            var conflictCandidates = entry.UnacceptedEvidence.ToList();
            if (!conflictCandidates.Any(x => x.ActualRecord.IsFinanciallyEquivalentTo(evidence.ActualRecord)))
                conflictCandidates.Add(evidence);

            var reconciled = entry.Conflicts.ToList();
            var committedEvidence = new List<BudgetSettlementEvidence>();
            var qualifyingCandidates = new List<BudgetSettlementEvidence>();

            foreach (var candidate in conflictCandidates)
            {
                var isCurrentCandidate = candidate.ActualRecord.IsFinanciallyEquivalentTo(evidence.ActualRecord);
                var qualifying = isCurrentCandidate
                    ? candidateQualifies
                    : ValidateSettlementEvidence(entry, candidate, now, out _);
                if (qualifying)
                    qualifyingCandidates.Add(candidate);

                var existingConflict = reconciled.FirstOrDefault(x =>
                    x.ConflictingActualRecord?.IsFinanciallyEquivalentTo(candidate.ActualRecord) == true);
                if (existingConflict is not null)
                {
                    if (qualifying && existingConflict.QualifyingEvidence is null)
                    {
                        reconciled.Remove(existingConflict);
                        reconciled.Add(existingConflict with
                        {
                            QualifyingEvidence = candidate,
                            QualificationEstablishedAtUtc = now.ToUniversalTime()
                        });
                    }
                    committedEvidence.Add(candidate);
                    continue;
                }

                reconciled.Add(new SettlementConflictEvidence(Guid.NewGuid(), entry.ReservationId,
                    entry.Correlation.RequestId, entry.AcceptedActual, candidate.ActualRecord,
                    IsSafeEvidenceReference(candidate.EvidenceReference, entry.OwnerToken)
                        ? candidate.EvidenceReference : reference,
                    now, entry.MonetaryBound.ConservativeBoundAmount, Guid.Empty,
                    CreateConflictIdentity(candidate), candidate, qualifying ? candidate : null,
                    qualifying && isCurrentCandidate && candidateQualifies ? now.ToUniversalTime() : null));
                committedEvidence.Add(candidate);
            }

            var existingIncident = entry.Incidents.FirstOrDefault(x => x.Kind == "SettlementConflict");
            var incident = existingIncident ?? new BudgetFinancialIncident(Guid.NewGuid(), entry.ReservationId,
                entry.Correlation.RequestId, entry.Correlation.OrganizationId, entry.Correlation.EmployeeId,
                "SettlementConflict", CreateConflictIdentity(evidence), now, true, true, true);

            var qualifyingAmount = qualifyingCandidates.Select(x => x.AuthoritativeTotal).DefaultIfEmpty(0m).Max();
            var dispute = Math.Max(GetDisputeProtection(entry),
                Math.Max(entry.MonetaryBound.ConservativeBoundAmount, qualifyingAmount));

            reconciled = reconciled.Select(conflict => conflict with
            {
                IncidentId = conflict.IncidentId == Guid.Empty ? incident.IncidentId : conflict.IncidentId,
                DisputedProtectionAmount = conflict.QualifyingEvidence is not null
                    ? Math.Max(conflict.DisputedProtectionAmount, dispute)
                    : Math.Max(conflict.DisputedProtectionAmount, entry.MonetaryBound.ConservativeBoundAmount)
            }).ToArray().ToList();

            if (reconciled.Select(x => x.DeduplicationIdentity).Distinct(StringComparer.Ordinal).Count() != reconciled.Count)
                throw new InvalidOperationException("Committed conflict evidence deduplication identity is duplicated.");

            var updated = entry with
            {
                Status = entry.AcceptedActual is null ? entry.Status : BudgetReservationStatus.Settled,
                UnacceptedEvidence = entry.UnacceptedEvidence.Where(x =>
                    !committedEvidence.Any(candidate => candidate.ActualRecord.IsFinanciallyEquivalentTo(x.ActualRecord))).ToArray(),
                Conflicts = reconciled,
                Incidents = existingIncident is null ? entry.Incidents.Append(incident).ToArray() : entry.Incidents
            };
            var next = new StoreState(_state);
            next.Reservations[evidence.RequestId] = updated;
            next.OrganizationSuspended = true;
            next.SuspendedEmployees.Add(entry.Correlation.EmployeeId);
            ValidateCandidateExposure(next, entry.Correlation.OrganizationId, entry.Correlation.EmployeeId, entry.OriginalPeriod);
            ValidateCandidateExposure(next, entry.Correlation.OrganizationId, entry.Correlation.EmployeeId, BudgetPeriod.FromUtc(now));
            next.Audit.Add(CreateAudit(updated, BudgetAuditEventKind.SettlementConflict, entry.Status,
                updated.Status, now, "Material settlement conflict retained.", entry.AcceptedActual?.AuthoritativeTotal,
                incident.IncidentId, reference, dispute));
            if (existingIncident is null)
                next.Audit.Add(CreateAudit(updated, BudgetAuditEventKind.FinancialIncident, updated.Status,
                    updated.Status, now, "SettlementConflict", entry.AcceptedActual?.AuthoritativeTotal,
                    incident.IncidentId, reference, dispute));
            next.Audit.Add(CreateAudit(updated, BudgetAuditEventKind.SpendingSuspended, updated.Status,
                updated.Status, now, "SpendingSuspended", entry.AcceptedActual?.AuthoritativeTotal,
                incident.IncidentId, reference, dispute));
            if (ShouldFail(BudgetStoreFailurePoint.BeforeAuditPreparation) ||
                ShouldFail(BudgetStoreFailurePoint.BeforeConflictAuditPreparation))
                throw new InvalidOperationException("Injected conflict audit preparation failure.");
            foreach (var auditEvent in next.Audit.Skip(_state.Audit.Count)) auditEvent.EnsureValid();
            if (ShouldFail(BudgetStoreFailurePoint.BeforeConflictPublication) ||
                ShouldFail(BudgetStoreFailurePoint.BeforeSettlementPublication))
                throw new InvalidOperationException("Injected conflict publication failure.");
            _state = next;
            return new(BudgetSettlementDisposition.ConflictingEvidence, evidence.RequestId, entry.ReservationId,
                entry.AcceptedActual?.AuthoritativeTotal, dispute, incident.IncidentId,
                "Conflicting evidence retained; disputed exposure and suspension committed.");
        }
        catch (OverflowException)
        {
            var protection = ProtectAfterCriticalFailure(entry, now, reference, "Settlement conflict preparation failed.",
                candidateQualifies ? evidence : null);
            return new(BudgetSettlementDisposition.OperationalFailure, evidence.RequestId, entry.ReservationId,
                entry.AcceptedActual?.AuthoritativeTotal, GetDisputeProtection(entry), null,
                $"Conflict preparation overflowed. {protection}");
        }
        catch (InvalidOperationException ex)
        {
            var protection = ProtectAfterCriticalFailure(entry, now, reference, "Settlement conflict preparation failed.",
                candidateQualifies ? evidence : null);
            return new(BudgetSettlementDisposition.OperationalFailure, evidence.RequestId, entry.ReservationId,
                entry.AcceptedActual?.AuthoritativeTotal, GetDisputeProtection(entry), null, $"{ex.Message} {protection}");
        }
    }

    private BudgetSettlementResult CommitConflictQualificationUpgrade(ReservationEntry entry,
        SettlementConflictEvidence priorConflict, BudgetSettlementEvidence evidence, DateTimeOffset now)
    {
        try
        {
            if (ShouldFail(BudgetStoreFailurePoint.DuringConflictPreparation))
                throw new InvalidOperationException("Injected dispute qualification preparation failure.");
            var applicableRetainedAmount = entry.UnacceptedEvidence
                .Where(x => ValidateSettlementEvidence(entry, x, now, out _))
                .Select(x => x.AuthoritativeTotal)
                .DefaultIfEmpty(0m)
                .Max();
            var requiredProtection = Math.Max(GetDisputeProtection(entry),
                Math.Max(entry.MonetaryBound.ConservativeBoundAmount,
                    Math.Max(evidence.AuthoritativeTotal, applicableRetainedAmount)));
            var updatedConflict = priorConflict with
            {
                QualifyingEvidence = evidence,
                QualificationEstablishedAtUtc = now.ToUniversalTime(),
                DisputedProtectionAmount = requiredProtection
            };
            var conflicts = entry.Conflicts.Select(x => x.ConflictId == priorConflict.ConflictId
                ? updatedConflict : x).ToArray();
            var updated = entry with
            {
                Conflicts = conflicts,
                UnacceptedEvidence = entry.UnacceptedEvidence.Where(x =>
                    !x.ActualRecord.IsFinanciallyEquivalentTo(evidence.ActualRecord)).ToArray()
            };
            var next = new StoreState(_state);
            next.Reservations[entry.Correlation.RequestId] = updated;
            next.OrganizationSuspended = true;
            next.SuspendedEmployees.Add(entry.Correlation.EmployeeId);
            ValidateCandidateExposure(next, entry.Correlation.OrganizationId, entry.Correlation.EmployeeId, entry.OriginalPeriod);
            ValidateCandidateExposure(next, entry.Correlation.OrganizationId, entry.Correlation.EmployeeId, BudgetPeriod.FromUtc(now));
            var protectionIncreased = requiredProtection > GetDisputeProtection(entry);
            var evidenceReference = IsSafeEvidenceReference(evidence.EvidenceReference, entry.OwnerToken)
                ? evidence.EvidenceReference : "conflict-evidence-unavailable";
            next.Audit.Add(CreateAudit(updated, BudgetAuditEventKind.SettlementConflict, entry.Status,
                updated.Status, now, protectionIncreased ? "conflict-protection-increased" : "conflict-qualification-updated",
                entry.AcceptedActual?.AuthoritativeTotal, priorConflict.IncidentId, evidenceReference, requiredProtection));
            if (ShouldFail(BudgetStoreFailurePoint.BeforeConflictAuditPreparation))
                throw new InvalidOperationException("Injected conflict qualification audit preparation failure.");
            next.Audit[^1].EnsureValid();
            if (ShouldFail(BudgetStoreFailurePoint.BeforeConflictQualificationPublication))
                throw new InvalidOperationException("Injected conflict qualification publication failure.");
            _state = next;
            return new(protectionIncreased ? BudgetSettlementDisposition.ConflictProtectionIncreased :
                    BudgetSettlementDisposition.ConflictQualificationUpdated,
                evidence.RequestId, entry.ReservationId, entry.AcceptedActual?.AuthoritativeTotal,
                requiredProtection, priorConflict.IncidentId,
                protectionIncreased ? "Conflict qualification committed and dispute protection increased." :
                    "Conflict qualification committed without reducing existing dispute protection.");
        }
        catch (OverflowException)
        {
            var protection = ProtectAfterCriticalFailure(entry, now, evidence.EvidenceReference,
                "Conflict qualification upgrade failed.", evidence);
            return new(BudgetSettlementDisposition.OperationalFailure, evidence.RequestId, entry.ReservationId,
                entry.AcceptedActual?.AuthoritativeTotal, GetDisputeProtection(entry), priorConflict.IncidentId,
                $"Conflict qualification upgrade overflowed. {protection}");
        }
        catch (InvalidOperationException ex)
        {
            var protection = ProtectAfterCriticalFailure(entry, now, evidence.EvidenceReference,
                "Conflict qualification upgrade failed.", evidence);
            return new(BudgetSettlementDisposition.OperationalFailure, evidence.RequestId, entry.ReservationId,
                entry.AcceptedActual?.AuthoritativeTotal, GetDisputeProtection(entry), priorConflict.IncidentId,
                $"{ex.Message} {protection}");
        }
    }

    private BudgetReservationResult RejectReservation(BudgetReservationRequest request, DateTimeOffset now,
        BudgetReservationDisposition disposition, string reason)
    {
        var correlation = request.Correlation;
        var requestId = correlation?.RequestId ?? Guid.Empty;
        var result = new BudgetReservationResult(disposition, null, null, reason);
        if (requestId == Guid.Empty || correlation is null) return result;
        try
        {
            var trustedOrganization = StringComparer.Ordinal.Equals(correlation.OrganizationId, _policies.TrustedOrganizationId)
                ? _policies.TrustedOrganizationId : null;
            string? trustedEmployee = null;
            string? trustedAgent = null;
            if (trustedOrganization is not null &&
                _policies.IdentityMapping.TryResolveEmployeeId(correlation.RegisteredAgentKey, out var mappedEmployee) &&
                StringComparer.Ordinal.Equals(mappedEmployee, correlation.EmployeeId))
            {
                trustedEmployee = mappedEmployee;
                trustedAgent = correlation.RegisteredAgentKey;
            }
            BudgetPolicyApprovalProvenance? trustedPolicy = null;
            if (request.Period.IsValid && _policies.TryGetPolicy(request.Period, out var approvedPolicy) &&
                request.BudgetPolicy is { } suppliedPolicy && suppliedPolicy.PolicyId == approvedPolicy.PolicyId &&
                StringComparer.Ordinal.Equals(suppliedPolicy.ApprovalReference, approvedPolicy.ApprovalReference))
                trustedPolicy = approvedPolicy;
            var next = new StoreState(_state);
            next.Audit.Add(new BudgetAuditEvent(Guid.NewGuid(), BudgetAuditEventKind.PreReservationRejected,
                requestId, null, correlation.ExecutionId == Guid.Empty ? null : correlation.ExecutionId,
                correlation.AssignmentId == Guid.Empty ? null : correlation.AssignmentId, trustedOrganization,
                trustedEmployee, trustedAgent, null, null, null,
                StringComparer.Ordinal.Equals(correlation.Currency, "USD") ? "USD" : null,
                trustedPolicy?.Period, trustedPolicy?.PolicyId, trustedPolicy?.ApprovalReference,
                null, null, null, null, null, null, null, null, now, reason, null));
            next.Audit[^1].EnsureValid();
            _state = next;
        }
        catch (InvalidOperationException)
        {
            return new(BudgetReservationDisposition.OperationalFailure, null, null,
                "Rejection audit preparation failed; no financial state was published.");
        }
        return result;
    }

    private T AppendExistingAudit<T>(ReservationEntry entry, DateTimeOffset now, BudgetAuditEventKind kind,
        string reason, string evidenceReference, T result)
    {
        try
        {
            var next = new StoreState(_state);
            next.Audit.Add(CreateAudit(entry, kind, entry.Status, entry.Status, now, reason, null, null, evidenceReference));
            next.Audit[^1].EnsureValid();
            _state = next;
        }
        catch (InvalidOperationException)
        {
            if (result is BudgetOperationResult operation)
                return (T)(object)new BudgetOperationResult(BudgetOperationDisposition.OperationalFailure,
                    operation.RequestId, operation.ReservationId, "Audit preparation failed; financial state unchanged.");
            if (result is BudgetReservationResult reservation)
                return (T)(object)new BudgetReservationResult(BudgetReservationDisposition.OperationalFailure,
                    null, reservation.ReservationId, "Audit preparation failed; financial state unchanged.");
            if (result is BudgetSettlementResult settlement)
                return (T)(object)(settlement with { Disposition = BudgetSettlementDisposition.OperationalFailure,
                    Reason = "Audit preparation failed; financial state unchanged." });
        }
        return result;
    }

    private BudgetOperationResult RecordOperationRejection(ReservationEntry entry, DateTimeOffset now,
        string reason, BudgetOperationDisposition disposition)
    {
        return AppendExistingAudit(entry, now, BudgetAuditEventKind.OperationRejected, reason,
            "rejected-operation", new BudgetOperationResult(disposition, entry.Correlation.RequestId, entry.ReservationId, reason));
    }

    private DispatchAuthorizationResult DispatchDenied(BudgetReservationHandle owner, DateTimeOffset now,
        DispatchDisposition disposition, ReservationEntry? entry, string reason)
    {
        if (entry is not null)
        {
            try
            {
                var next = new StoreState(_state);
                next.Audit.Add(CreateAudit(entry, BudgetAuditEventKind.DispatchRejected, entry.Status, entry.Status,
                    now, disposition.ToString(), null, null, "dispatch-rejected"));
                next.Audit[^1].EnsureValid();
                _state = next;
            }
            catch (InvalidOperationException)
            {
                disposition = DispatchDisposition.OperationalFailure;
                reason = "Dispatch rejection audit preparation failed.";
            }
        }
        return new DispatchAuthorizationResult(disposition, owner.ReservationId, owner.RequestId, now, reason);
    }

    private BudgetSettlementResult SettlementRejected(Guid requestId, Guid reservationId,
        ReservationEntry? entry, DateTimeOffset now, string reason)
    {
        var result = new BudgetSettlementResult(BudgetSettlementDisposition.Rejected, requestId,
            reservationId == Guid.Empty ? null : reservationId, null, entry is null ? 0m : GetDisputeProtection(entry),
            entry?.Incidents.FirstOrDefault()?.IncidentId, reason);
        if (entry is not null)
            return AppendExistingAudit(entry, now, BudgetAuditEventKind.OperationRejected,
                "settlement-evidence-rejected", "rejected-settlement-evidence", result);
        if (requestId == Guid.Empty) return result;
        try
        {
            if (!AppendUncorrelatedAudit(requestId, now, "settlement-identity-rejected"))
                return result with { Disposition = BudgetSettlementDisposition.OperationalFailure,
                    Reason = "Settlement rejection audit preparation failed; no financial state changed." };
        }
        catch (InvalidOperationException)
        {
            return result with { Disposition = BudgetSettlementDisposition.OperationalFailure,
                Reason = "Settlement rejection audit preparation failed; no financial state changed." };
        }
        return result;
    }

    private bool TryGetOwned(BudgetReservationHandle owner, out ReservationEntry entry)
    {
        entry = null!;
        try { owner.EnsureValid(); }
        catch (InvalidOperationException) { return false; }
        if (!_state.Reservations.TryGetValue(owner.RequestId, out var found) ||
            found.ReservationId != owner.ReservationId || found.OwnerToken != owner.OwnerToken)
            return false;
        entry = found;
        return true;
    }

    private static Guid NewOwnerToken()
    {
        Guid token;
        do { token = new Guid(RandomNumberGenerator.GetBytes(16)); } while (token == Guid.Empty);
        return token;
    }

    private static bool IsEquivalentRequest(ReservationEntry existing, BudgetReservationRequest request)
    {
        if (request.Correlation is null || request.BudgetPolicy is null || request.MonetaryBound is null ||
            request.MonetaryBound.Policy is null || request.MonetaryBound.CalculationInput is null ||
            request.MonetaryBound.CalculationResult is null || request.MonetaryBound.VerifiedInputAssessment is null)
            return false;
        var incoming = request.Correlation;
        var original = existing.Correlation;
        var bound = request.MonetaryBound;
        var retainedBound = existing.MonetaryBound;
        return original.RequestId == incoming.RequestId && original.ExecutionId == incoming.ExecutionId &&
            original.AssignmentId == incoming.AssignmentId && original.OrganizationId == incoming.OrganizationId &&
            original.EmployeeId == incoming.EmployeeId && original.RegisteredAgentKey == incoming.RegisteredAgentKey &&
            original.Provider == incoming.Provider && original.RequestedModel == incoming.RequestedModel &&
            original.RequestedProcessingTier == incoming.RequestedProcessingTier && original.RequestedRegion == incoming.RequestedRegion &&
            original.Currency == incoming.Currency && SameInstant(original.RequestOccurredAtUtc, incoming.RequestOccurredAtUtc) &&
            existing.OriginalPeriod == request.Period && SamePolicy(existing.BudgetPolicy, request.BudgetPolicy) &&
            retainedBound.Policy == bound.Policy && retainedBound.CalculationInput == bound.CalculationInput &&
            retainedBound.CalculationResult == bound.CalculationResult &&
            retainedBound.VerifiedInputAssessment == bound.VerifiedInputAssessment &&
            retainedBound.EnforcedMaximumOutputTokens == bound.EnforcedMaximumOutputTokens &&
            retainedBound.VerifiedMaximumAttempts == bound.VerifiedMaximumAttempts &&
            retainedBound.PolicyEvidenceIdentity == bound.PolicyEvidenceIdentity &&
            retainedBound.CoverageEvidenceReference == bound.CoverageEvidenceReference &&
            retainedBound.ConservativeBoundAmount == bound.ConservativeBoundAmount;
    }

    private static bool SameInstant(DateTimeOffset left, DateTimeOffset right) =>
        left != default && right != default && left.ToUniversalTime() == right.ToUniversalTime();

    private static FinancialExposureComponents CalculateExposure(string organizationId, string? employeeId,
        BudgetPeriod period, IEnumerable<ReservationEntry> entries)
    {
        decimal settled = 0m, current = 0m, carry = 0m, dispute = 0m;
        checked
        {
            foreach (var entry in entries)
            {
                if (!StringComparer.Ordinal.Equals(entry.Correlation.OrganizationId, organizationId) ||
                    (employeeId is not null && !StringComparer.Ordinal.Equals(entry.Correlation.EmployeeId, employeeId))) continue;
                if (entry.AcceptedActual is { } accepted && accepted.OriginalUsageRecord.RequestId == entry.Correlation.RequestId &&
                    entry.OriginalPeriod == period)
                    settled += accepted.AuthoritativeTotal;

                if (entry.Conflicts.Count > 0 && entry.OriginalPeriod.CompareTo(period) <= 0)
                {
                    dispute += GetDisputeProtection(entry);
                    continue;
                }
                if (entry.Conflicts.Count > 0) continue;
                if (entry.Status is not (BudgetReservationStatus.Reserved or BudgetReservationStatus.Dispatched or BudgetReservationStatus.Unresolved)) continue;
                if (entry.OriginalPeriod == period) current += entry.MonetaryBound.ConservativeBoundAmount;
                else if (entry.OriginalPeriod.CompareTo(period) < 0) carry += entry.MonetaryBound.ConservativeBoundAmount;
            }
        }
        return new FinancialExposureComponents(settled, current, carry, dispute);
    }

    private static decimal GetDisputeProtection(ReservationEntry entry) =>
        entry.Conflicts.Count == 0 ? 0m : entry.Conflicts.Max(x => x.DisputedProtectionAmount);

    private static BudgetReservationSnapshot CreateReservationSnapshot(ReservationEntry entry,
        BudgetPeriod evaluationPeriod, DateTimeOffset wallClockUtc, DateTimeOffset watermarkUtc)
    {
        var dispute = entry.OriginalPeriod.CompareTo(evaluationPeriod) <= 0 ? GetDisputeProtection(entry) : 0m;
        var active = dispute == 0m && entry.Status is BudgetReservationStatus.Reserved or BudgetReservationStatus.Dispatched or BudgetReservationStatus.Unresolved;
        var current = active && entry.OriginalPeriod == evaluationPeriod ? entry.MonetaryBound.ConservativeBoundAmount : 0m;
        var carry = active && entry.OriginalPeriod.CompareTo(evaluationPeriod) < 0 ? entry.MonetaryBound.ConservativeBoundAmount : 0m;
        return new BudgetReservationSnapshot(entry.ReservationId, entry.Correlation, entry.OriginalPeriod,
            evaluationPeriod, entry.BudgetPolicy, entry.MonetaryBound, entry.Status, entry.Consumption,
            entry.Observations, entry.AcceptedActual, current, carry, dispute,
            entry.Conflicts, entry.Incidents, entry.Resolutions, entry.UnacceptedEvidence,
            wallClockUtc, watermarkUtc, entry.DispatchAuthorizedAtUtc);
    }

    private static BudgetAuditEvent CreateAudit(ReservationEntry entry, BudgetAuditEventKind kind,
        BudgetReservationStatus? previous, BudgetReservationStatus? resulting, DateTimeOffset occurredAt,
        string reason, decimal? settledAmount, Guid? incidentId, string? evidenceReference,
        decimal? disputeExposure = null)
    {
        var correlation = entry.Correlation;
        return new BudgetAuditEvent(Guid.NewGuid(), kind, correlation.RequestId, entry.ReservationId,
            correlation.ExecutionId, correlation.AssignmentId, correlation.OrganizationId, correlation.EmployeeId,
            correlation.RegisteredAgentKey, correlation.Provider, correlation.RequestedModel,
            correlation.RequestedProcessingTier, correlation.Currency, entry.OriginalPeriod,
            entry.BudgetPolicy.PolicyId, entry.BudgetPolicy.ApprovalReference,
            entry.MonetaryBound.Policy.PolicyId, entry.MonetaryBound.Policy.ApprovalReference,
            entry.MonetaryBound.ConservativeBoundAmount, settledAmount, disputeExposure, incidentId,
            previous, resulting, occurredAt, reason, evidenceReference);
    }

    private static BudgetFinancialIncident CreateIncident(ReservationEntry entry, DateTimeOffset now,
        string kind, string evidenceIdentity) => new(Guid.NewGuid(), entry.ReservationId,
        entry.Correlation.RequestId, entry.Correlation.OrganizationId, entry.Correlation.EmployeeId,
        kind, evidenceIdentity, now, true, true, true);

    private bool AppendUncorrelatedAudit(Guid requestId, DateTimeOffset now, string reason)
    {
        if (requestId == Guid.Empty) return false;
        try
        {
            var next = new StoreState(_state);
            next.Audit.Add(new BudgetAuditEvent(EventId: Guid.NewGuid(), Kind: BudgetAuditEventKind.OperationRejected,
                RequestId: requestId, ReservationId: null, ExecutionId: null, AssignmentId: null,
                OrganizationId: null, EmployeeId: null, RegisteredAgentKey: null, Provider: null,
                RequestedModel: null, RequestedProcessingTier: null, Currency: null, OriginalPeriod: null,
                BudgetPolicyId: null, BudgetApprovalReference: null, MonetaryBoundPolicyId: null,
                MonetaryBoundApprovalReference: null, ReservedAmount: null, SettledAmount: null,
                DisputeExposure: null, IncidentId: null, PreviousState: null, ResultingState: null,
                OccurredAtUtc: now, ReasonOrDisposition: reason, EvidenceReference: "rejected-operation"));
            next.Audit[^1].EnsureValid();
            _state = next;
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private bool ShouldFail(BudgetStoreFailurePoint point) => _failurePoints.Remove(point);

    private FinancialClockObservation ObserveFinancialTime()
    {
        var wallClockUtc = _timeProvider.GetUtcNow().ToUniversalTime();
        var regressed = _financialTimeWatermarkUtc is { } watermark && wallClockUtc < watermark;
        // Observe time independently of candidate publication so rejected mutations cannot forget it.
        if (!regressed) _financialTimeWatermarkUtc = wallClockUtc;
        var effectiveUtc = _financialTimeWatermarkUtc ?? wallClockUtc;
        return new FinancialClockObservation(wallClockUtc, effectiveUtc, effectiveUtc, regressed);
    }

    private void ValidateCandidateExposure(StoreState candidate, string organizationId,
        string employeeId, BudgetPeriod period)
    {
        var organization = CalculateExposure(organizationId, null, period, candidate.Reservations.Values);
        var employee = CalculateExposure(organizationId, employeeId, period, candidate.Reservations.Values);
        var organizationLimit = _policies.TryGetPolicy(period, out var policy) ? policy.OrganizationLimit : decimal.MaxValue;
        var employeeLimit = _policies.TryGetPolicy(period, out policy) && policy.EmployeeAllocations.TryGetValue(employeeId, out var limit)
            ? limit : decimal.MaxValue;
        _ = organization.Available(organizationLimit);
        _ = employee.Available(employeeLimit);
    }

    private string ProtectAfterCriticalFailure(ReservationEntry entry, DateTimeOffset now,
        string? evidenceReference, string reason, BudgetSettlementEvidence? candidateEvidence = null)
    {
        try
        {
            if (ShouldFail(BudgetStoreFailurePoint.BeforeCriticalProtectionPreparation))
                throw new InvalidOperationException("Injected critical-protection preparation failure.");
            var current = GetCommittedReservation(entry);
            var identity = IsSafeEvidenceReference(evidenceReference, current.OwnerToken) ? evidenceReference! : reason;
            var existing = current.Incidents.FirstOrDefault(x => x.Kind == "OperationalControlFailure" && x.EvidenceIdentity == identity);
            var unaccepted = AddUnacceptedEvidence(current.UnacceptedEvidence, candidateEvidence);
            var incident = existing ?? new BudgetFinancialIncident(Guid.NewGuid(), current.ReservationId,
                current.Correlation.RequestId, current.Correlation.OrganizationId, current.Correlation.EmployeeId,
                "OperationalControlFailure", identity, now, true, true, true);
            var updated = current with
            {
                Incidents = existing is null ? current.Incidents.Append(incident).ToArray() : current.Incidents,
                UnacceptedEvidence = unaccepted
            };
            var next = new StoreState(_state);
            next.Reservations[current.Correlation.RequestId] = updated;
            next.OrganizationSuspended = true;
            next.SuspendedEmployees.Add(current.Correlation.EmployeeId);
            ValidateCandidateExposure(next, current.Correlation.OrganizationId, current.Correlation.EmployeeId, current.OriginalPeriod);
            ValidateCandidateExposure(next, current.Correlation.OrganizationId, current.Correlation.EmployeeId, BudgetPeriod.FromUtc(now));
            if (existing is null)
                AddCriticalFailureAudit(next, updated, current.Status, now, incident, evidenceReference);
            foreach (var auditEvent in next.Audit.Skip(_state.Audit.Count)) auditEvent.EnsureValid();
            if (ShouldFail(BudgetStoreFailurePoint.BeforeCriticalProtectionPublication))
                throw new InvalidOperationException("Injected critical-protection publication failure.");
            _state = next;
            return "Critical financial incident and suspension evidence were atomically committed; existing authorization latches were preserved.";
        }
        catch (Exception ex) when (ex is InvalidOperationException or OverflowException)
        {
            _failClosed = true;
            try
            {
                if (ShouldFail(BudgetStoreFailurePoint.BeforeCriticalFallbackPreparation))
                    throw new InvalidOperationException("Injected critical fallback preparation failure.");
                var current = GetCommittedReservation(entry);
                var identity = IsSafeEvidenceReference(evidenceReference, current.OwnerToken) ? evidenceReference! : reason;
                var existing = current.Incidents.FirstOrDefault(x => x.Kind == "OperationalControlFailure" && x.EvidenceIdentity == identity);
                var incident = existing ?? new BudgetFinancialIncident(Guid.NewGuid(), current.ReservationId,
                    current.Correlation.RequestId, current.Correlation.OrganizationId, current.Correlation.EmployeeId,
                    "OperationalControlFailure", identity, now, true, true, true);
                var updated = current with
                {
                    Incidents = existing is null ? current.Incidents.Append(incident).ToArray() : current.Incidents,
                    UnacceptedEvidence = AddUnacceptedEvidence(current.UnacceptedEvidence, candidateEvidence)
                };
                var fallback = new StoreState(_state);
                fallback.Reservations[current.Correlation.RequestId] = updated;
                fallback.OrganizationSuspended = true;
                fallback.SuspendedEmployees.Add(current.Correlation.EmployeeId);
                ValidateCandidateExposure(fallback, current.Correlation.OrganizationId, current.Correlation.EmployeeId, current.OriginalPeriod);
                ValidateCandidateExposure(fallback, current.Correlation.OrganizationId, current.Correlation.EmployeeId, BudgetPeriod.FromUtc(now));
                if (existing is null)
                    AddCriticalFailureAudit(fallback, updated, current.Status, now, incident, evidenceReference);
                if (ShouldFail(BudgetStoreFailurePoint.BeforeCriticalFallbackAuditValidation))
                    throw new InvalidOperationException("Injected critical fallback audit validation failure.");
                foreach (var auditEvent in fallback.Audit.Skip(_state.Audit.Count)) auditEvent.EnsureValid();
                if (ShouldFail(BudgetStoreFailurePoint.BeforeCriticalFallbackPublication))
                    throw new InvalidOperationException("Injected critical fallback publication failure.");
                _state = fallback;
                return "The emergency fail-closed latch is active and fallback incident, suspension, and audit evidence were atomically committed.";
            }
            catch (Exception fallbackException) when (fallbackException is InvalidOperationException or OverflowException)
            {
                return $"The emergency fail-closed authorization latch is active, but critical fallback evidence was not published; previously committed accounting and reservation evidence remain unchanged. Normal protection failed ({ex.GetType().Name}); fallback failed ({fallbackException.GetType().Name}).";
            }
        }
    }

    private ReservationEntry GetCommittedReservation(ReservationEntry fallback)
    {
        if (_state.Reservations.TryGetValue(fallback.Correlation.RequestId, out var current) &&
            current.ReservationId == fallback.ReservationId)
            return current;
        throw new InvalidOperationException("Committed reservation disappeared before critical protection.");
    }

    private static IReadOnlyList<BudgetSettlementEvidence> AddUnacceptedEvidence(
        IReadOnlyList<BudgetSettlementEvidence> existing, BudgetSettlementEvidence? candidate)
    {
        if (candidate is null || existing.Any(x => x.ActualRecord.IsFinanciallyEquivalentTo(candidate.ActualRecord)))
            return existing;
        return existing.Append(candidate).ToArray();
    }

    private static void AddCriticalFailureAudit(StoreState candidate, ReservationEntry updated,
        BudgetReservationStatus status, DateTimeOffset now, BudgetFinancialIncident incident, string? evidenceReference)
    {
        var auditReference = IsSafeEvidenceReference(evidenceReference, updated.OwnerToken)
            ? evidenceReference : "operational-control-failure";
        candidate.Audit.Add(CreateAudit(updated, BudgetAuditEventKind.FinancialIncident, status,
            status, now, "OperationalControlFailure", null, incident.IncidentId, auditReference));
        candidate.Audit.Add(CreateAudit(updated, BudgetAuditEventKind.SpendingSuspended, status,
            status, now, "SpendingSuspended", null, incident.IncidentId, auditReference));
    }

    private static bool IsSafeEvidenceReference(string? value) => IsSafeEvidenceReference(value, null);

    private static bool IsSafeEvidenceReference(string? value, Guid? privateOwnerToken) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 256 &&
        value.All(character => char.IsAsciiLetterOrDigit(character) || "-_.:/#@{}()".Contains(character)) &&
        (privateOwnerToken is null || !new[] { "N", "D", "B", "P", "X" }.Any(format =>
            value.Contains(privateOwnerToken.Value.ToString(format), StringComparison.OrdinalIgnoreCase)));

    private static bool IsAllowedUnresolvedReasonCode(string? value) => value is
        "synthetic-unknown-usage" or "unknown-usage" or "usage-unavailable" or
        "usage-incomplete" or "provider-usage-missing" or "settlement-unavailable";

    private readonly record struct FinancialClockObservation(DateTimeOffset WallClockUtc,
        DateTimeOffset EffectiveUtc, DateTimeOffset WatermarkUtc, bool Regressed);

    private static string CreateConflictIdentity(BudgetSettlementEvidence evidence)
    {
        var normalized = evidence.ActualRecord with { CalculatedAt = default };
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(normalized)));
    }

    private sealed record ReservationEntry(Guid ReservationId, Guid OwnerToken,
        PreDispatchCorrelation Correlation, BudgetPeriod OriginalPeriod,
        BudgetPolicyApprovalProvenance BudgetPolicy, MonetaryBoundProvenance MonetaryBound,
        BudgetReservationStatus Status, AuthorizationConsumptionEvidence? Consumption,
        IReadOnlyList<ProviderDispatchObservation> Observations, BudgetSettlementEvidence? AcceptedActual,
        IReadOnlyList<BudgetSettlementEvidence> UnacceptedEvidence,
        IReadOnlyList<SettlementConflictEvidence> Conflicts, IReadOnlyList<BudgetFinancialIncident> Incidents,
        IReadOnlyList<IncidentResolutionEvidence> Resolutions, DateTimeOffset? DispatchAuthorizedAtUtc);

    private sealed class StoreState
    {
        public StoreState() { }
        public StoreState(StoreState source)
        {
            Reservations = new Dictionary<Guid, ReservationEntry>(source.Reservations);
            Audit = new List<BudgetAuditEvent>(source.Audit);
            SuspendedEmployees = new HashSet<string>(source.SuspendedEmployees, StringComparer.Ordinal);
            OrganizationSuspended = source.OrganizationSuspended;
        }

        public Dictionary<Guid, ReservationEntry> Reservations { get; } = [];
        public List<BudgetAuditEvent> Audit { get; } = [];
        public HashSet<string> SuspendedEmployees { get; } = new(StringComparer.Ordinal);
        public bool OrganizationSuspended { get; set; }
    }
}
