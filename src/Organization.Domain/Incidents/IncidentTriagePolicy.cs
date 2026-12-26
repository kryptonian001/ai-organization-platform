using System.Collections.Immutable;
using Organization.Domain.Employees;
using Organization.Domain.Resources;

namespace Organization.Domain.Incidents;

public static class IncidentTriagePolicy
{
    public const string Version = "CTO-003-v1";

    public static IncidentTriageResult Evaluate(
        IncidentObservation observation,
        PilotResourceScope approvedScope)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(approvedScope);

        if (observation.IncidentId == Guid.Empty ||
            observation.ObservationId == Guid.Empty)
        {
            throw new ArgumentException(
                "Incident and observation identities are required.",
                nameof(observation));
        }

        if (observation.ObservedAtUtc == default ||
            observation.ObservedAtUtc.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException(
                "A UTC observation timestamp is required.",
                nameof(observation));
        }

        if (!StringComparer.Ordinal.Equals(
                observation.OrganizationId,
                approvedScope.OrganizationId) ||
            !StringComparer.Ordinal.Equals(
                observation.WebsiteId,
                approvedScope.WebsiteId))
        {
            throw new InvalidOperationException(
                "Incident observation is outside the approved pilot scope.");
        }

        var investigationRoles =
            ImmutableArray.Create(EmployeeRole.SRE);

        return observation.Outcome switch
        {
            WebsiteObservationOutcome.Healthy =>
                CreateResult(
                    observation,
                    IncidentEvidenceClassification.ObservedCondition,
                    IncidentSeverity.Unclassified,
                    ImmutableArray<EmployeeRole>.Empty),

            WebsiteObservationOutcome.Degraded =>
                CreateResult(
                    observation,
                    IncidentEvidenceClassification.ObservedCondition,
                    IncidentSeverity.Medium,
                    investigationRoles),

            WebsiteObservationOutcome.Unavailable =>
                CreateResult(
                    observation,
                    IncidentEvidenceClassification.ObservedCondition,
                    IncidentSeverity.High,
                    investigationRoles),

            WebsiteObservationOutcome.Inconclusive =>
                CreateResult(
                    observation,
                    IncidentEvidenceClassification.Inconclusive,
                    IncidentSeverity.Unclassified,
                    investigationRoles),

            _ => throw new ArgumentOutOfRangeException(
                nameof(observation),
                "Unsupported observation outcome.")
        };
    }

    private static IncidentTriageResult CreateResult(
        IncidentObservation observation,
        IncidentEvidenceClassification evidenceClassification,
        IncidentSeverity severity,
        ImmutableArray<EmployeeRole> requiredRoles)
    {
        return new IncidentTriageResult(
            observation,
            evidenceClassification,
            severity,
            requiredRoles,
            Version);
    }
}