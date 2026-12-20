namespace Organization.Domain.Employees;

public enum EmployeeResponsibility
{
    TechnicalOversight = 1,
    WorkPlanning,
    WorkAssignment,
    ReleaseReadinessReview,

    WebsiteMonitoring,
    IncidentDetection,
    IncidentInvestigation,
    IncidentReporting,

    RemediationPlanning,
    IsolatedRemediation,

    TestPlanning,
    IndependentValidation,
    ValidationEvidence
}