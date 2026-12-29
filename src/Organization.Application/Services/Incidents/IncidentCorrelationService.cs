using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Domain.Incidents;

namespace Organization.Application.Services.Incidents;

public sealed class IncidentCorrelationService(
    ApprovedPilotResources approvedResources,
    ApprovedWebsiteMonitoring approval,
    TimeProvider timeProvider)
    : ICorrelatedIncidentEvidenceReader
{
    public const int RecentObservationCapacity = 256;

    public const int RecoveredIncidentCapacity = 32;

    private readonly object _sync = new();

    private readonly Dictionary<Guid, WebsiteHealthObservation>
        _recentObservations = [];

    private readonly Queue<Guid> _observationOrder = new();

    private readonly Queue<CorrelatedWebsiteIncident>
        _recoveredIncidents = new();

    private CorrelatedWebsiteIncident? _activeIncident;

    private DateTimeOffset? _lastObservedAtUtc;

    public CorrelatedWebsiteIncident? ActiveIncident
    {
        get
        {
            RequireScope(
                approval.OrganizationId,
                approval.WebsiteId);

            lock (_sync)
            {
                return _activeIncident;
            }
        }
    }

    public IReadOnlyList<CorrelatedWebsiteIncident>
        GetRecoveredIncidents()
    {
        RequireScope(
            approval.OrganizationId,
            approval.WebsiteId);

        lock (_sync)
        {
            return _recoveredIncidents.ToArray();
        }
    }

    public IReadOnlyList<WebsiteHealthObservation>
        GetRecentObservations()
    {
        RequireScope(
            approval.OrganizationId,
            approval.WebsiteId);

        lock (_sync)
        {
            return _observationOrder
                .Select(id => _recentObservations[id])
                .ToArray();
        }
    }

    public void Record(
        WebsiteHealthObservation observation,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(observation);

        RequireScope(
            observation.OrganizationId,
            observation.WebsiteId);

        ValidateObservation(observation);

        lock (_sync)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (_recentObservations.TryGetValue(
                    observation.ObservationId,
                    out var previous))
            {
                if (previous != observation)
                {
                    throw new InvalidOperationException(
                        "Conflicting observation identity.");
                }

                // Exact duplicate: no state change.
                return;
            }

            if (!IsFresh(
                    observation,
                    timeProvider.GetUtcNow()))
            {
                throw new InvalidOperationException(
                    "Monitoring observation is stale or invalid.");
            }

            if (_lastObservedAtUtc is { } last &&
                observation.ObservedAtUtc <= last)
            {
                throw new InvalidOperationException(
                    "Out-of-order monitoring observation.");
            }

            UpdateIncident(observation);

            RememberObservation(observation);

            _lastObservedAtUtc =
                observation.ObservedAtUtc;
        }
    }

    public Task<IncidentObservation?> ReadLatestAsync(
        string organizationId,
        string websiteId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        RequireScope(organizationId, websiteId);

        lock (_sync)
        {
            cancellationToken.ThrowIfCancellationRequested();

            return Task.FromResult(
                GetCurrentEvidence());
        }
    }

    public bool TryClaimIncident(
        IncidentObservation expectedObservation,
        Guid executionId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ArgumentNullException.ThrowIfNull(expectedObservation);

        if (executionId == Guid.Empty)
        {
            throw new ArgumentException(
                "Execution identity is required.",
                nameof(executionId));
        }

        RequireScope(
            expectedObservation.OrganizationId,
            expectedObservation.WebsiteId);

        lock (_sync)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var current = GetCurrentEvidence();

            if (_activeIncident is null ||
                current is null ||
                current != expectedObservation ||
                _activeIncident.AdmittedExecutionId is not null)
            {
                return false;
            }

            _activeIncident = _activeIncident with
            {
                AdmittedExecutionId = executionId
            };

            return true;
        }
    }

    private void UpdateIncident(
        WebsiteHealthObservation observation)
    {
        if (_activeIncident is null)
        {
            if (IsAdverse(observation.Outcome))
            {
                _activeIncident =
                    new CorrelatedWebsiteIncident(
                        Guid.NewGuid(),
                        observation,
                        observation,
                        AdmittedExecutionId: null,
                        RecoveredAtUtc: null);
            }

            return;
        }

        var updated = _activeIncident with
        {
            LatestObservation = observation
        };

        if (observation.Outcome ==
            WebsiteObservationOutcome.Healthy)
        {
            var recovered = updated with
            {
                RecoveredAtUtc =
                    observation.ObservedAtUtc
            };

            _recoveredIncidents.Enqueue(recovered);

            while (_recoveredIncidents.Count >
                   RecoveredIncidentCapacity)
            {
                _recoveredIncidents.Dequeue();
            }

            _activeIncident = null;

            return;
        }

        // An inconclusive observation does not establish recovery.
        _activeIncident = updated;
    }

    private void RememberObservation(
        WebsiteHealthObservation observation)
    {
        _recentObservations.Add(
            observation.ObservationId,
            observation);

        _observationOrder.Enqueue(
            observation.ObservationId);

        while (_observationOrder.Count >
               RecentObservationCapacity)
        {
            var expired = _observationOrder.Dequeue();

            _recentObservations.Remove(expired);
        }
    }

    private IncidentObservation? GetCurrentEvidence()
    {
        var incident = _activeIncident;

        if (incident is null)
        {
            return null;
        }

        var latest = incident.LatestObservation;

        if (!IsAdverse(latest.Outcome) ||
            !IsFresh(
                latest,
                timeProvider.GetUtcNow()))
        {
            return null;
        }

        return new IncidentObservation(
            incident.IncidentId,
            latest.ObservationId,
            latest.OrganizationId,
            latest.WebsiteId,
            latest.ObservedAtUtc,
            latest.Outcome);
    }

    private bool IsFresh(
        WebsiteHealthObservation observation,
        DateTimeOffset now)
    {
        var maximumAge =
            approval.Interval + approval.Timeout;

        return observation.ObservedAtUtc <= now &&
               now - observation.ObservedAtUtc <= maximumAge;
    }

    private void RequireScope(
        string organizationId,
        string websiteId)
    {
        var scope = approvedResources.Scope;

        if (scope is null ||
            !StringComparer.Ordinal.Equals(
                scope.OrganizationId,
                approval.OrganizationId) ||
            !StringComparer.Ordinal.Equals(
                scope.WebsiteId,
                approval.WebsiteId) ||
            !StringComparer.Ordinal.Equals(
                organizationId,
                approval.OrganizationId) ||
            !StringComparer.Ordinal.Equals(
                websiteId,
                approval.WebsiteId))
        {
            throw new InvalidOperationException(
                "Incident correlation authority unavailable.");
        }
    }

    private static bool IsAdverse(
        WebsiteObservationOutcome outcome)
    {
        return outcome is
            WebsiteObservationOutcome.Degraded or
            WebsiteObservationOutcome.Unavailable;
    }

    private static void ValidateObservation(
        WebsiteHealthObservation observation)
    {
        if (observation.ObservationId == Guid.Empty ||
            observation.ObservedAtUtc == default ||
            observation.ObservedAtUtc.Offset != TimeSpan.Zero ||
            observation.Elapsed < TimeSpan.Zero ||
            !Enum.IsDefined(observation.Outcome) ||
            !Enum.IsDefined(observation.Reason) ||
            !HasValidEvidenceShape(observation))
        {
            throw new ArgumentException(
                "Invalid website monitoring observation.",
                nameof(observation));
        }
    }

    private static bool HasValidEvidenceShape(
        WebsiteHealthObservation observation)
    {
        var status = observation.HttpStatusCode;

        return
            (observation.Outcome, observation.Reason) switch
            {
                (
                    WebsiteObservationOutcome.Healthy,
                    WebsiteObservationReason.SuccessfulResponse
                ) => status is >= 200 and <= 299,

                (
                    WebsiteObservationOutcome.Degraded,
                    WebsiteObservationReason.SlowResponse
                ) => status is >= 200 and <= 299,

                (
                    WebsiteObservationOutcome.Degraded,
                    WebsiteObservationReason.RemoteTimeout
                ) => status == 408,

                (
                    WebsiteObservationOutcome.Degraded,
                    WebsiteObservationReason.RemoteThrottling
                ) => status == 429,

                (
                    WebsiteObservationOutcome.Unavailable,
                    WebsiteObservationReason.ServerError
                ) => status is >= 500 and <= 599,

                (
                    WebsiteObservationOutcome.Unavailable,
                    WebsiteObservationReason.RequestTimeout
                ) => status is null,

                (
                    WebsiteObservationOutcome.Inconclusive,
                    WebsiteObservationReason.TransportFailure
                ) => status is null,

                (
                    WebsiteObservationOutcome.Inconclusive,
                    WebsiteObservationReason.UnexpectedStatus
                ) => status is >= 100 and <= 499 &&
                     status is not (>= 200 and <= 299) &&
                     status != 408 &&
                     status != 429,

                _ => false
            };
    }
}