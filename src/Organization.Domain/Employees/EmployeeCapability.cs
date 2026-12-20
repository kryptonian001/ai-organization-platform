namespace Organization.Domain.Employees;

public enum EmployeeCapability
{
    ReadAssignedContext = 1,
    ReadAssignedEvidence,
    RequestEscalation,

    ClassifyIncident,
    ProposeAssignments,
    AssessReleaseReadiness,

    ReadWebsiteDiagnostics,
    ReportIncidentFindings,

    ReadApprovedRepositoryRevision,
    ProposeRemediation,
    ApplyIsolatedRemediation,
    RunImplementationChecks,

    ReviewCandidateDiff,
    RunIndependentValidationChecks,
    RecordValidationEvidence
}