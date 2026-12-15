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
            var now = _timeProvider.GetUtcNow().ToUniversalTime();
            if (!TryValidateRequest(request, now, out var canonicalPolicy, out var reason, out var missingPolicy))
                return RejectReservation(request, now, missingPolicy ? BudgetReservationDisposition.MissingPolicy : BudgetReservationDisposition.InvalidRequest, reason);

            var requestId = request.Correlation.RequestId;
            if (_state.Reservations.TryGetValue(requestId, out var existing))
            {
                var equivalent = IsEquivalentRequest(existing, request, canonicalPolicy!);
                var result = new BudgetReservationResult(
                    equivalent ? BudgetReservationDisposition.DuplicateRequest : BudgetReservationDisposition.Conflict,
                    null, existing.ReservationId, equivalent ? "Request identity already exists." : "Request identity conflicts with retained provenance.");
                return AppendExistingAudit(existing, now, BudgetAuditEventKind.DuplicateOperation, result.Reason, existing.ReservationId.ToString("D"), result);
            }

            if (_state.OrganizationSuspended || _state.SuspendedEmployees.Contains(request.Correlation.EmployeeId))
                return RejectReservation(request, now, BudgetReservationDisposition.SuspendedScope, "Organization or employee spending is suspended.");

            var currentPeriod = BudgetPeriod.FromUtc(now);
            if (_state.LatestAdmissionAtUtc is { } latest && (now < latest || currentPeriod.CompareTo(BudgetPeriod.FromUtc(latest)) < 0))
                return RejectReservation(request, now, BudgetReservationDisposition.OperationalFailure, "Trusted admission clock regressed.");

            try
            {
                if (ShouldFail(BudgetStoreFailurePoint.DuringAccountPreparation))
                    throw new OverflowException("Injected account preparation failure.");
                var orgExposure = CalculateExposure(request.Correlation.OrganizationId, null, currentPeriod, _state.Reservations.Values);
                var employeeExposure = CalculateExposure(request.Correlation.OrganizationId, request.Correlation.EmployeeId, currentPeriod, _state.Reservations.Values);
                var organizationAvailable = orgExposure.Available(canonicalPolicy!.OrganizationLimit);
                var employeeAvailable = employeeExposure.Available(canonicalPolicy.EmployeeAllocations[request.Correlation.EmployeeId]);
                if (request.MonetaryBound.ConservativeBoundAmount > organizationAvailable ||
                    request.MonetaryBound.ConservativeBoundAmount > employeeAvailable)
                    return RejectReservation(request, now, BudgetReservationDisposition.InsufficientCapacity, "Organization or employee capacity is insufficient.");

                var reservationId = Guid.NewGuid();
                var ownerToken = NewOwnerToken();
                var correlation = request.Correlation with { AdmittedAtUtc = now };
                var entry = new ReservationEntry(reservationId, ownerToken, correlation, currentPeriod,
                    canonicalPolicy!, request.MonetaryBound, BudgetReservationStatus.Reserved, null,
                    Array.Empty<ProviderDispatchObservation>(), null, Array.Empty<BudgetSettlementEvidence>(),
                    Array.Empty<SettlementConflictEvidence>(), Array.Empty<BudgetFinancialIncident>(),
                    Array.Empty<IncidentResolutionEvidence>());
                var next = new StoreState(_state);
                next.Reservations.Add(requestId, entry);
                next.LatestAdmissionAtUtc = now;
                ValidateCandidateExposure(next, request.Correlation.OrganizationId, request.Correlation.EmployeeId, currentPeriod);
                if (ShouldFail(BudgetStoreFailurePoint.BeforeAuditPreparation))
                    throw new InvalidOperationException("Injected reservation audit preparation failure.");
                next.Audit.Add(CreateAudit(entry, BudgetAuditEventKind.ReservationApproved, null,
                    BudgetReservationStatus.Reserved, now, "Created", null, null, null));
                next.Audit[^1].EnsureValid();
                if (ShouldFail(BudgetStoreFailurePoint.BeforeReservationPublication))
                    throw new InvalidOperationException("Injected reservation publication failure.");
                _state = next;
                return new BudgetReservationResult(BudgetReservationDisposition.Created,
                    new BudgetReservationHandle(reservationId, ownerToken, requestId), reservationId, "Reservation created.");
            }
            catch (OverflowException)
            {
                return RejectReservation(request, now, BudgetReservationDisposition.OperationalFailure, "Checked financial arithmetic overflowed; no reservation was published.");
            }
            catch (InvalidOperationException ex)
            {
                return RejectReservation(request, now, BudgetReservationDisposition.OperationalFailure, ex.Message);
            }
        }
    }

    public bool RecordAuthorizationConsumption(BudgetReservationHandle owner, AuthorizationConsumptionEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(evidence);
        lock (_sync)
        {
            var now = _timeProvider.GetUtcNow().ToUniversalTime();
            if (!TryGetOwned(owner, out var entry)) return false;
            var valid = IsValidConsumption(entry, evidence, now);
            if (!valid)
            {
                AppendExistingAudit(entry, now, BudgetAuditEventKind.AuthorizationConsumptionRejected,
                    "Authorization consumption evidence was invalid or mismatched.", "authorization-consumption-rejected", false);
                return false;
            }
            if (entry.Consumption is not null)
            {
                var equivalent = entry.Consumption == NormalizeConsumption(evidence);
                AppendExistingAudit(entry, now, BudgetAuditEventKind.DuplicateOperation,
                    equivalent ? "Authorization consumption was already recorded." : "Conflicting consumption evidence was rejected.",
                    "authorization-consumption", false);
                return false;
            }
            if (entry.Status != BudgetReservationStatus.Reserved)
            {
                AppendExistingAudit(entry, now, BudgetAuditEventKind.AuthorizationConsumptionRejected,
                    "Authorization consumption requires Reserved lifecycle.", "authorization-consumption-state", false);
                return false;
            }

            try
            {
                var next = new StoreState(_state);
                var updated = entry with { Consumption = NormalizeConsumption(evidence) };
                next.Reservations[entry.Correlation.RequestId] = updated;
                if (ShouldFail(BudgetStoreFailurePoint.BeforeAuditPreparation))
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
            var now = _timeProvider.GetUtcNow().ToUniversalTime();
            if (!TryGetOwned(owner, out var entry))
                return DispatchDenied(owner, now, DispatchDisposition.InvalidOwnership, null, "Owner capability is invalid.");
            if (entry.Status != BudgetReservationStatus.Reserved)
                return DispatchDenied(owner, now,
                    entry.Status == BudgetReservationStatus.Dispatched ? DispatchDisposition.AlreadyDispatched : DispatchDisposition.InvalidReservationState,
                    entry, "Reservation is not Reserved.");
            if (entry.Consumption is null)
                return DispatchDenied(owner, now, DispatchDisposition.AuthorizationNotConsumed, entry, "Authorization consumption is not committed.");
            if (!MatchesConsumption(entry, entry.Consumption))
                return DispatchDenied(owner, now, DispatchDisposition.AuthorizationMismatch, entry, "Authorization scope does not match reservation.");
            if (entry.Consumption.IssuedAtUtc > entry.Consumption.ConsumedAtUtc ||
                entry.Consumption.ConsumedAtUtc > now || now >= entry.Consumption.ExpiresAtUtc)
                return DispatchDenied(owner, now, DispatchDisposition.AuthorizationExpired, entry, "Authorization is not valid at dispatch time.");
            if (_state.OrganizationSuspended || _state.SuspendedEmployees.Contains(entry.Correlation.EmployeeId))
                return DispatchDenied(owner, now, DispatchDisposition.SuspendedScope, entry, "Organization or employee spending is suspended.");

            try
            {
                var next = new StoreState(_state);
                var updated = entry with { Status = BudgetReservationStatus.Dispatched };
                next.Reservations[entry.Correlation.RequestId] = updated;
                if (ShouldFail(BudgetStoreFailurePoint.BeforeAuditPreparation))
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
            var now = _timeProvider.GetUtcNow().ToUniversalTime();
            if (!TryGetOwned(owner, out var entry))
                return new(BudgetOperationDisposition.InvalidOwnership, owner.RequestId, owner.ReservationId, "Owner capability is invalid.");
            if (!IsSafeEvidenceReference(evidenceReference))
                return RecordOperationRejection(entry, now, "No-dispatch evidence reference is invalid.", BudgetOperationDisposition.Rejected);
            if (entry.Status == BudgetReservationStatus.Released)
                return AppendExistingAudit(entry, now, BudgetAuditEventKind.DuplicateOperation,
                    "Reservation was already released.", evidenceReference, new BudgetOperationResult(BudgetOperationDisposition.Duplicate, owner.RequestId, entry.ReservationId, "Already released."));
            if (entry.Status != BudgetReservationStatus.Reserved)
                return RecordOperationRejection(entry, now, "Only a Reserved reservation can be released.", BudgetOperationDisposition.InvalidState);

            try
            {
                var next = new StoreState(_state);
                var updated = entry with { Status = BudgetReservationStatus.Released };
                next.Reservations[owner.RequestId] = updated;
                ValidateCandidateExposure(next, entry.Correlation.OrganizationId, entry.Correlation.EmployeeId, BudgetPeriod.FromUtc(now));
                if (ShouldFail(BudgetStoreFailurePoint.BeforeAuditPreparation))
                    throw new InvalidOperationException("Injected release audit preparation failure.");
                next.Audit.Add(CreateAudit(updated, BudgetAuditEventKind.ConfirmedPreDispatchRelease,
                    BudgetReservationStatus.Reserved, BudgetReservationStatus.Released, now,
                    "Released", null, null, evidenceReference));
                next.Audit[^1].EnsureValid();
                _state = next;
                return new(BudgetOperationDisposition.Succeeded, owner.RequestId, owner.ReservationId, "Released with trusted no-dispatch evidence.");
            }
            catch (InvalidOperationException ex)
            {
                return new(BudgetOperationDisposition.OperationalFailure, owner.RequestId, owner.ReservationId, ex.Message);
            }
        }
    }

    public BudgetOperationResult MarkUnresolved(Guid requestId, string reasonCode)
    {
        if (requestId == Guid.Empty) throw new ArgumentException("Request identity is required.", nameof(requestId));
        if (!IsSafeEvidenceReference(reasonCode)) throw new ArgumentException("Reason code is invalid.", nameof(reasonCode));
        lock (_sync)
        {
            var now = _timeProvider.GetUtcNow().ToUniversalTime();
            if (!_state.Reservations.TryGetValue(requestId, out var entry))
                return new(BudgetOperationDisposition.Rejected, requestId, null, "Unknown request identity.");
            if (entry.Status == BudgetReservationStatus.Unresolved)
                return AppendExistingAudit(entry, now, BudgetAuditEventKind.DuplicateOperation,
                    "Unresolved exposure is already retained.", reasonCode, new BudgetOperationResult(BudgetOperationDisposition.Duplicate, requestId, entry.ReservationId, "Already unresolved."));
            if (entry.Status != BudgetReservationStatus.Dispatched)
                return RecordOperationRejection(entry, now, "Only a possibly dispatched reservation can become Unresolved.", BudgetOperationDisposition.InvalidState);

            try
            {
                var next = new StoreState(_state);
                var updated = entry with { Status = BudgetReservationStatus.Unresolved };
                next.Reservations[requestId] = updated;
                if (ShouldFail(BudgetStoreFailurePoint.BeforeAuditPreparation))
                    throw new InvalidOperationException("Injected unresolved audit preparation failure.");
                next.Audit.Add(CreateAudit(updated, BudgetAuditEventKind.UnresolvedExposure,
                    BudgetReservationStatus.Dispatched, BudgetReservationStatus.Unresolved, now,
                    reasonCode, null, null, reasonCode));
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
            var now = _timeProvider.GetUtcNow().ToUniversalTime();
            if (evidence.RequestId == Guid.Empty || !_state.Reservations.TryGetValue(evidence.RequestId, out var entry) ||
                entry.ReservationId != evidence.ReservationId)
                return SettlementRejected(evidence.RequestId, evidence.ReservationId, "Reservation/request identity mismatch.");
            if (entry.Status is not (BudgetReservationStatus.Dispatched or BudgetReservationStatus.Unresolved or BudgetReservationStatus.Settled))
                return SettlementRejected(evidence.RequestId, entry.ReservationId, "Settlement requires possible-dispatch lifecycle.");
            if (!MatchesSettlementCorrelation(entry, evidence, out var correlationReason))
                return SettlementRejected(evidence.RequestId, entry.ReservationId, correlationReason);

            if (entry.AcceptedActual is not null)
            {
                if (entry.AcceptedActual.ActualRecord.IsFinanciallyEquivalentTo(evidence.ActualRecord))
                {
                    if (!ValidateSettlementEvidence(entry, evidence, now, out var duplicateReason))
                        return SettlementRejected(evidence.RequestId, entry.ReservationId, duplicateReason);
                    return new(BudgetSettlementDisposition.IdenticalDuplicate, evidence.RequestId, entry.ReservationId,
                        entry.AcceptedActual.AuthoritativeTotal, GetDisputeProtection(entry), entry.Incidents.FirstOrDefault()?.IncidentId,
                        "Equivalent accepted settlement already exists.");
                }
                return CommitConflict(entry, evidence, now, ValidateSettlementEvidence(entry, evidence, now, out _));
            }
            if (entry.Conflicts.Count > 0 || entry.UnacceptedEvidence.Any(x =>
                !x.ActualRecord.IsFinanciallyEquivalentTo(evidence.ActualRecord)))
                return CommitConflict(entry, evidence, now, ValidateSettlementEvidence(entry, evidence, now, out _));

            if (!ValidateSettlementEvidence(entry, evidence, now, out var evidenceReason))
            {
                if (entry.Status is BudgetReservationStatus.Dispatched or BudgetReservationStatus.Unresolved)
                    return CommitUnresolvedSettlement(entry, evidence, now, evidenceReason);
                return SettlementRejected(evidence.RequestId, entry.ReservationId, evidenceReason);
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
                if (ShouldFail(BudgetStoreFailurePoint.BeforeAuditPreparation))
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
                var overBound = evidence.AuthoritativeTotal > entry.MonetaryBound.ConservativeBoundAmount;
                if (overBound) ProtectAfterCriticalFailure(entry, now, evidence.EvidenceReference,
                    "Over-bound posting failed.", evidence);
                return new(BudgetSettlementDisposition.OperationalFailure, evidence.RequestId, entry.ReservationId,
                    null, GetDisputeProtection(entry), null, "Settlement arithmetic overflowed; prior exposure retained.");
            }
            catch (InvalidOperationException ex)
            {
                var overBound = evidence.ActualRecord.Status is UsageCostStatus.Calculated or UsageCostStatus.KnownZero &&
                    evidence.AuthoritativeTotal > entry.MonetaryBound.ConservativeBoundAmount;
                if (overBound) ProtectAfterCriticalFailure(entry, now, evidence.EvidenceReference,
                    "Over-bound posting failed.", evidence);
                return new(BudgetSettlementDisposition.OperationalFailure, evidence.RequestId, entry.ReservationId,
                    null, GetDisputeProtection(entry), null, ex.Message);
            }
        }
    }

    public BudgetReservationSnapshot? FindByRequestId(Guid requestId)
    {
        if (requestId == Guid.Empty) throw new ArgumentException("Request identity is required.", nameof(requestId));
        lock (_sync)
        {
            if (!_state.Reservations.TryGetValue(requestId, out var entry)) return null;
            if (ShouldFail(BudgetStoreFailurePoint.BeforeSnapshotConstruction))
                throw new InvalidOperationException("Injected reservation snapshot construction failure.");
            var period = BudgetPeriod.FromUtc(_timeProvider.GetUtcNow());
            if (_state.LatestAdmissionAtUtc is { } latestAdmission)
            {
                var latestPeriod = BudgetPeriod.FromUtc(latestAdmission);
                if (period.CompareTo(latestPeriod) < 0) period = latestPeriod;
            }
            if (period.CompareTo(entry.OriginalPeriod) < 0) period = entry.OriginalPeriod;
            try
            {
                return CreateReservationSnapshot(entry, period, _state.Reservations.Values);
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
                var snapshots = relevant.Select(x => CreateReservationSnapshot(x, period, all)).ToArray();
                var disputes = relevant.SelectMany(x => x.Conflicts).ToArray();
                var incidents = all.Where(x => StringComparer.Ordinal.Equals(x.Correlation.OrganizationId, organizationId))
                    .SelectMany(x => x.Incidents).DistinctBy(x => x.IncidentId).ToArray();
                var resolutions = all.Where(x => StringComparer.Ordinal.Equals(x.Correlation.OrganizationId, organizationId))
                    .SelectMany(x => x.Resolutions).DistinctBy(x => x.ResolutionIdentity).ToArray();
                var audit = _state.Audit.Where(x => StringComparer.Ordinal.Equals(x.OrganizationId, organizationId) &&
                    (StringComparer.Ordinal.Equals(x.EmployeeId, employeeId) || x.EmployeeId is null)).ToArray();
                return new BudgetAccountSnapshot(organizationId, employeeId, period, "USD",
                    policy.OrganizationLimit, orgExposure, _state.OrganizationSuspended,
                    policy.EmployeeAllocations[employeeId], employeeExposure, _state.SuspendedEmployees.Contains(employeeId),
                    snapshots, disputes, incidents, audit, resolutions);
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
            reason = "Caller budget-policy provenance differs from the immutable synthetic canonical policy.";
            return false;
        }
        if (!ValidateBound(request.MonetaryBound, correlation, now, out reason)) return false;
        reason = string.Empty;
        return true;
    }

    private static bool ValidateBound(MonetaryBoundProvenance bound, PreDispatchCorrelation correlation,
        DateTimeOffset now, out string reason)
    {
        if (bound.Policy is null || bound.CalculationInput is null || bound.CalculationResult is null ||
            bound.VerifiedInputAssessment is null || bound.Policy.PolicyId == Guid.Empty ||
            bound.CalculationInput.RequestId != correlation.RequestId || bound.CalculationResult.RequestId != correlation.RequestId ||
            bound.CalculationResult.PolicyId != bound.Policy.PolicyId || bound.CalculationResult.Status != RequestCostBoundStatus.Bounded ||
            !bound.CalculationResult.IsBounded || !StringComparer.Ordinal.Equals(bound.CalculationResult.Currency, "USD") ||
            !StringComparer.Ordinal.Equals(bound.Policy.Currency, "USD") || !bound.Policy.BillingCoverageVerified ||
            !StringComparer.Ordinal.Equals(bound.Policy.Provider, correlation.Provider) ||
            !StringComparer.Ordinal.Equals(bound.Policy.Model, correlation.RequestedModel) ||
            !StringComparer.Ordinal.Equals(bound.Policy.RequestedProcessingTier, correlation.RequestedProcessingTier) ||
            bound.CalculationInput.Provider != bound.Policy.Provider || bound.CalculationInput.Model != bound.Policy.Model ||
            bound.CalculationInput.RequestedProcessingTier != bound.Policy.RequestedProcessingTier ||
            bound.CalculationInput.MaximumInputTokens != bound.VerifiedInputAssessment.MaximumInputTokens ||
            !bound.VerifiedInputAssessment.IsVerified || !bound.CalculationInput.InputLimitVerified ||
            !bound.CalculationInput.OutputLimitVerified || !bound.CalculationInput.AttemptLimitVerified ||
            bound.CalculationInput.MaximumOutputTokens != bound.EnforcedMaximumOutputTokens ||
            bound.CalculationInput.MaximumAttempts != bound.VerifiedMaximumAttempts ||
            bound.EnforcedMaximumOutputTokens <= 0 || bound.VerifiedMaximumAttempts <= 0 ||
            bound.CalculationInput.MaximumInputTokens is not > 0 ||
            bound.CalculationInput.MaximumInputTokens > bound.Policy.MaximumSupportedInputTokens ||
            bound.EnforcedMaximumOutputTokens > bound.Policy.MaximumSupportedOutputTokens ||
            bound.VerifiedMaximumAttempts > bound.Policy.MaximumSupportedAttempts ||
            bound.CalculationInput.RequestedAt == default ||
            bound.CalculationInput.RequestedAt.ToUniversalTime() < correlation.RequestOccurredAtUtc.ToUniversalTime() ||
            bound.CalculationInput.RequestedAt.ToUniversalTime() < bound.Policy.EffectiveFrom.ToUniversalTime() ||
            bound.CalculationInput.RequestedAt.ToUniversalTime() >= bound.Policy.ExpiresAt.ToUniversalTime() ||
            bound.CalculationInput.RequestedAt.ToUniversalTime() > now ||
            now < bound.Policy.EffectiveFrom.ToUniversalTime() || now >= bound.Policy.ExpiresAt.ToUniversalTime() ||
            string.IsNullOrWhiteSpace(bound.Policy.ApprovalReference) || string.IsNullOrWhiteSpace(bound.PolicyEvidenceIdentity) ||
            string.IsNullOrWhiteSpace(bound.CoverageEvidenceReference) || bound.ConservativeBoundAmount <= 0m ||
            bound.CalculationResult.MaximumInputCost is null || bound.CalculationResult.MaximumOutputCost is null ||
            bound.CalculationResult.MaximumAdditionalCost is null || bound.CalculationResult.MaximumTotalCost is null ||
            bound.CalculationResult.MaximumInputCost < 0m || bound.CalculationResult.MaximumOutputCost < 0m ||
            bound.CalculationResult.MaximumAdditionalCost < 0m || bound.CalculationResult.MaximumTotalCost <= 0m)
        {
            reason = "Monetary-bound evidence is missing, unverified, unsupported, or inconsistent.";
            return false;
        }
        try
        {
            var componentTotal = checked(bound.CalculationResult.MaximumInputCost.Value +
                bound.CalculationResult.MaximumOutputCost.Value + bound.CalculationResult.MaximumAdditionalCost.Value);
            if (componentTotal != bound.CalculationResult.MaximumTotalCost.Value ||
                bound.ConservativeBoundAmount != bound.CalculationResult.MaximumTotalCost.Value)
            {
                reason = "Bound amount does not equal the checked calculator result components.";
                return false;
            }
        }
        catch (OverflowException)
        {
            reason = "Bound evidence component arithmetic overflowed.";
            return false;
        }
        reason = string.Empty;
        return true;
    }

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

    private bool IsValidConsumption(ReservationEntry entry, AuthorizationConsumptionEvidence evidence, DateTimeOffset now)
    {
        try { evidence.EnsureValid(); }
        catch (InvalidOperationException) { return false; }
        return evidence.RequestId == entry.Correlation.RequestId && evidence.ReservationId == entry.ReservationId &&
            evidence.AgentName == entry.Correlation.RegisteredAgentKey && evidence.Provider == entry.Correlation.Provider &&
            evidence.Model == entry.Correlation.RequestedModel && evidence.ProcessingTier == entry.Correlation.RequestedProcessingTier &&
            evidence.IssuedAtUtc.ToUniversalTime() <= evidence.ConsumedAtUtc.ToUniversalTime() &&
            evidence.ConsumedAtUtc.ToUniversalTime() <= now && now < evidence.ExpiresAtUtc.ToUniversalTime();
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

    private bool MatchesSettlementCorrelation(ReservationEntry entry, BudgetSettlementEvidence evidence, out string reason)
    {
        var usage = evidence.OriginalUsageRecord;
        var actual = evidence.ActualRecord;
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
            !StringComparer.Ordinal.Equals(usage.Currency, "USD") ||
            !FinancialUsageCostRecordValidator.MatchesUsage(usage, actual, out _) ||
            !FinancialUsageCostRecordValidator.TryValidate(actual, out _))
        {
            reason = "Settlement identity does not match the immutable original request correlation.";
            return false;
        }
        reason = string.Empty;
        return true;
    }

    private bool ValidateSettlementEvidence(ReservationEntry entry, BudgetSettlementEvidence evidence,
        DateTimeOffset now, out string reason)
    {
        var actual = evidence.ActualRecord;
        if (!MatchesSettlementCorrelation(entry, evidence, out reason)) return false;
        if (!IsSafeEvidenceReference(evidence.EvidenceReference) || string.IsNullOrWhiteSpace(evidence.PricingSnapshotIdentity) ||
            evidence.CalculatedAtUtc == default || evidence.CalculatedAtUtc.ToUniversalTime() > now ||
            evidence.Currency != "USD" || actual.Currency != evidence.Currency || actual.PricingId is null ||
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
        var dedupe = CreateConflictIdentity(evidence);
        if (entry.Conflicts.Any(x => x.ConflictingActualRecord?.IsFinanciallyEquivalentTo(evidence.ActualRecord) == true))
            return new(BudgetSettlementDisposition.IdenticalDuplicate, evidence.RequestId, entry.ReservationId,
                entry.AcceptedActual?.AuthoritativeTotal, GetDisputeProtection(entry), entry.Conflicts[0].IncidentId,
                "Equivalent conflict evidence was already retained.");
        try
        {
            if (ShouldFail(BudgetStoreFailurePoint.DuringConflictPreparation))
                throw new InvalidOperationException("Injected dispute and incident preparation failure.");
            var candidateAmount = candidateQualifies ? evidence.AuthoritativeTotal : 0m;
            var priorCandidateAmount = entry.UnacceptedEvidence.Select(x => x.AuthoritativeTotal).DefaultIfEmpty(0m).Max();
            var dispute = Math.Max(GetDisputeProtection(entry),
                Math.Max(entry.MonetaryBound.ConservativeBoundAmount, Math.Max(candidateAmount, priorCandidateAmount)));
            var existingIncident = entry.Incidents.FirstOrDefault(x => x.Kind == "SettlementConflict");
            var incident = existingIncident ?? new BudgetFinancialIncident(Guid.NewGuid(), entry.ReservationId,
                entry.Correlation.RequestId, entry.Correlation.OrganizationId, entry.Correlation.EmployeeId,
                "SettlementConflict", dedupe, now, true, true, true);
            var conflictCandidates = entry.UnacceptedEvidence.Append(evidence).ToArray();
            var conflicts = conflictCandidates.Select(candidate => new SettlementConflictEvidence(Guid.NewGuid(),
                entry.ReservationId, entry.Correlation.RequestId, entry.AcceptedActual, candidate.ActualRecord,
                IsSafeEvidenceReference(candidate.EvidenceReference) ? candidate.EvidenceReference : reference, now,
                dispute, incident.IncidentId, CreateConflictIdentity(candidate))).ToArray();
            var next = new StoreState(_state);
            var updated = entry with
            {
                Status = entry.AcceptedActual is null ? entry.Status : BudgetReservationStatus.Settled,
                UnacceptedEvidence = Array.Empty<BudgetSettlementEvidence>(),
                Conflicts = entry.Conflicts.Concat(conflicts).ToArray(),
                Incidents = existingIncident is null ? entry.Incidents.Append(incident).ToArray() : entry.Incidents
            };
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
            if (ShouldFail(BudgetStoreFailurePoint.BeforeAuditPreparation))
                throw new InvalidOperationException("Injected conflict audit preparation failure.");
            foreach (var auditEvent in next.Audit.Skip(_state.Audit.Count)) auditEvent.EnsureValid();
            if (ShouldFail(BudgetStoreFailurePoint.BeforeSettlementPublication))
                throw new InvalidOperationException("Injected conflict publication failure.");
            _state = next;
            return new(BudgetSettlementDisposition.ConflictingEvidence, evidence.RequestId, entry.ReservationId,
                entry.AcceptedActual?.AuthoritativeTotal, dispute, incident.IncidentId,
                "Conflicting evidence retained; disputed exposure and suspension committed.");
        }
        catch (OverflowException)
        {
            ProtectAfterCriticalFailure(entry, now, reference, "Settlement conflict preparation failed.",
                candidateQualifies ? evidence : null);
            return new(BudgetSettlementDisposition.OperationalFailure, evidence.RequestId, entry.ReservationId,
                entry.AcceptedActual?.AuthoritativeTotal, GetDisputeProtection(entry), null,
                "Conflict preparation failed; prior exposure retained and financial control suspended.");
        }
        catch (InvalidOperationException ex)
        {
            ProtectAfterCriticalFailure(entry, now, reference, "Settlement conflict preparation failed.",
                candidateQualifies ? evidence : null);
            return new(BudgetSettlementDisposition.OperationalFailure, evidence.RequestId, entry.ReservationId,
                entry.AcceptedActual?.AuthoritativeTotal, GetDisputeProtection(entry), null, ex.Message);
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
            var next = new StoreState(_state);
            var budgetPolicyId = request.BudgetPolicy?.PolicyId;
            var monetaryPolicyId = request.MonetaryBound?.Policy?.PolicyId;
            var proposedAmount = request.MonetaryBound?.ConservativeBoundAmount;
            next.Audit.Add(new BudgetAuditEvent(Guid.NewGuid(), BudgetAuditEventKind.PreReservationRejected,
                requestId, null, correlation.ExecutionId, correlation.AssignmentId, correlation.OrganizationId,
                correlation.EmployeeId, correlation.RegisteredAgentKey, correlation.Provider, correlation.RequestedModel,
                correlation.RequestedProcessingTier, correlation.Currency, request.Period.IsValid ? request.Period : null,
                budgetPolicyId is { } budgetId && budgetId != Guid.Empty ? budgetId : null,
                request.BudgetPolicy?.ApprovalReference,
                monetaryPolicyId is { } monetaryId && monetaryId != Guid.Empty ? monetaryId : null,
                request.MonetaryBound?.Policy?.ApprovalReference,
                proposedAmount is >= 0m ? proposedAmount : null, null, null, null, null, null, now,
                reason, null));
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
        }
        return result;
    }

    private BudgetOperationResult RecordOperationRejection(ReservationEntry entry, DateTimeOffset now,
        string reason, BudgetOperationDisposition disposition)
    {
        return AppendExistingAudit(entry, now, BudgetAuditEventKind.DuplicateOperation, reason,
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

    private static BudgetSettlementResult SettlementRejected(Guid requestId, Guid reservationId, string reason) =>
        new(BudgetSettlementDisposition.Rejected, requestId,
            reservationId == Guid.Empty ? null : reservationId, null, 0m, null, reason);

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

    private static bool IsEquivalentRequest(ReservationEntry existing, BudgetReservationRequest request,
        BudgetPolicyApprovalProvenance canonicalPolicy)
    {
        var c = request.Correlation;
        var old = existing.Correlation;
        return old.RequestId == c.RequestId && old.ExecutionId == c.ExecutionId && old.AssignmentId == c.AssignmentId &&
            old.OrganizationId == c.OrganizationId && old.EmployeeId == c.EmployeeId &&
            old.RegisteredAgentKey == c.RegisteredAgentKey && old.Provider == c.Provider &&
            old.RequestedModel == c.RequestedModel && old.RequestedProcessingTier == c.RequestedProcessingTier &&
            old.RequestedRegion == c.RequestedRegion && old.Currency == c.Currency &&
            old.RequestOccurredAtUtc.ToUniversalTime() == c.RequestOccurredAtUtc.ToUniversalTime() &&
            existing.OriginalPeriod == request.Period && existing.BudgetPolicy.PolicyId == canonicalPolicy.PolicyId &&
            existing.MonetaryBound.Policy.PolicyId == request.MonetaryBound.Policy.PolicyId &&
            existing.MonetaryBound.ConservativeBoundAmount == request.MonetaryBound.ConservativeBoundAmount &&
            existing.MonetaryBound.CalculationResult == request.MonetaryBound.CalculationResult;
    }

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

                if (entry.Conflicts.Count > 0)
                {
                    dispute += GetDisputeProtection(entry);
                    continue;
                }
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
        BudgetPeriod evaluationPeriod, IEnumerable<ReservationEntry> all)
    {
        var dispute = GetDisputeProtection(entry);
        var active = dispute == 0m && entry.Status is BudgetReservationStatus.Reserved or BudgetReservationStatus.Dispatched or BudgetReservationStatus.Unresolved;
        var current = active && entry.OriginalPeriod == evaluationPeriod ? entry.MonetaryBound.ConservativeBoundAmount : 0m;
        var carry = active && entry.OriginalPeriod.CompareTo(evaluationPeriod) < 0 ? entry.MonetaryBound.ConservativeBoundAmount : 0m;
        var incidents = entry.Incidents;
        return new BudgetReservationSnapshot(entry.ReservationId, entry.Correlation, entry.OriginalPeriod,
            evaluationPeriod, entry.BudgetPolicy, entry.MonetaryBound, entry.Status, entry.Consumption,
            entry.Observations, entry.AcceptedActual, current, carry, dispute,
            entry.Conflicts, incidents, entry.Resolutions);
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

    private bool ShouldFail(BudgetStoreFailurePoint point) => _failurePoints.Remove(point);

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

    private void ProtectAfterCriticalFailure(ReservationEntry entry, DateTimeOffset now,
        string? evidenceReference, string reason, BudgetSettlementEvidence? candidateEvidence = null)
    {
        var identity = string.IsNullOrWhiteSpace(evidenceReference) ? reason : evidenceReference;
        var existing = entry.Incidents.FirstOrDefault(x => x.Kind == "OperationalControlFailure" && x.EvidenceIdentity == identity);
        var unaccepted = entry.UnacceptedEvidence;
        if (entry.AcceptedActual is null && candidateEvidence is not null &&
            !unaccepted.Any(x => x.ActualRecord.IsFinanciallyEquivalentTo(candidateEvidence.ActualRecord)))
            unaccepted = unaccepted.Append(candidateEvidence).ToArray();
        if (existing is not null)
        {
            var protectedState = new StoreState(_state);
            protectedState.Reservations[entry.Correlation.RequestId] = entry with { UnacceptedEvidence = unaccepted };
            protectedState.OrganizationSuspended = true;
            protectedState.SuspendedEmployees.Add(entry.Correlation.EmployeeId);
            _state = protectedState;
            return;
        }
        var incident = new BudgetFinancialIncident(Guid.NewGuid(), entry.ReservationId,
            entry.Correlation.RequestId, entry.Correlation.OrganizationId, entry.Correlation.EmployeeId,
            "OperationalControlFailure", identity, now, true, true, true);
        var next = new StoreState(_state);
        var updated = entry with { Incidents = entry.Incidents.Append(incident).ToArray(), UnacceptedEvidence = unaccepted };
        next.Reservations[entry.Correlation.RequestId] = updated;
        next.OrganizationSuspended = true;
        next.SuspendedEmployees.Add(entry.Correlation.EmployeeId);
        var auditReference = IsSafeEvidenceReference(evidenceReference) ? evidenceReference : "operational-control-failure";
        next.Audit.Add(CreateAudit(updated, BudgetAuditEventKind.FinancialIncident, entry.Status,
            entry.Status, now, "OperationalControlFailure", null, incident.IncidentId, auditReference));
        next.Audit.Add(CreateAudit(updated, BudgetAuditEventKind.SpendingSuspended, entry.Status,
            entry.Status, now, "SpendingSuspended", null, incident.IncidentId, auditReference));
        next.Audit[^2].EnsureValid();
        next.Audit[^1].EnsureValid();
        _state = next;
    }

    private static bool IsSafeEvidenceReference(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 256 && !value.Any(char.IsControl);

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
        IReadOnlyList<IncidentResolutionEvidence> Resolutions);

    private sealed class StoreState
    {
        public StoreState() { }
        public StoreState(StoreState source)
        {
            Reservations = new Dictionary<Guid, ReservationEntry>(source.Reservations);
            Audit = new List<BudgetAuditEvent>(source.Audit);
            SuspendedEmployees = new HashSet<string>(source.SuspendedEmployees, StringComparer.Ordinal);
            OrganizationSuspended = source.OrganizationSuspended;
            LatestAdmissionAtUtc = source.LatestAdmissionAtUtc;
        }

        public Dictionary<Guid, ReservationEntry> Reservations { get; } = [];
        public List<BudgetAuditEvent> Audit { get; } = [];
        public HashSet<string> SuspendedEmployees { get; } = new(StringComparer.Ordinal);
        public bool OrganizationSuspended { get; set; }
        public DateTimeOffset? LatestAdmissionAtUtc { get; set; }
    }
}
