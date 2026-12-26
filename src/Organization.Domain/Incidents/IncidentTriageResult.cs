using System.Collections.Immutable;
using Organization.Domain.Employees;

namespace Organization.Domain.Incidents;

public enum IncidentSeverity
{
    Unclassified = 0,
    Medium = 1,
    High = 2
}

public enum IncidentEvidenceClassification
{
    ObservedCondition = 1,
    Inconclusive = 2
}

public sealed record IncidentTriageResult(
    IncidentObservation Observation,
    IncidentEvidenceClassification EvidenceClassification,
    IncidentSeverity Severity,
    ImmutableArray<EmployeeRole> RequiredRoles,
    string PolicyVersion);