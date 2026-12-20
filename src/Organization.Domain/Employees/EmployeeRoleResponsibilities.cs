using System.Collections.Immutable;

namespace Organization.Domain.Employees;

public static class EmployeeRoleResponsibilities
{
    private static readonly ImmutableArray<EmployeeResponsibility> CtoResponsibilities =
    [
        EmployeeResponsibility.TechnicalOversight,
        EmployeeResponsibility.WorkPlanning,
        EmployeeResponsibility.WorkAssignment,
        EmployeeResponsibility.ReleaseReadinessReview
    ];

    private static readonly ImmutableArray<EmployeeResponsibility> SoftwareEngineerResponsibilities =
    [
            EmployeeResponsibility.RemediationPlanning,
            EmployeeResponsibility.IsolatedRemediation
    ];

    private static readonly ImmutableArray<EmployeeResponsibility> SreResponsibilities =
    [
        EmployeeResponsibility.WebsiteMonitoring,
        EmployeeResponsibility.IncidentDetection,
        EmployeeResponsibility.IncidentInvestigation,
        EmployeeResponsibility.IncidentReporting
    ];

    private static readonly ImmutableArray<EmployeeResponsibility> QaEngineerResponsibilities =
    [
        EmployeeResponsibility.TestPlanning,
            EmployeeResponsibility.IndependentValidation,
            EmployeeResponsibility.ValidationEvidence
    ];


    public const bool HumanReleaseApprovalRequired = true;

    public static ImmutableArray<EmployeeResponsibility> Get(
    EmployeeRole role)
    {
        return role switch
        {
            EmployeeRole.CTO => CtoResponsibilities,
            EmployeeRole.SRE => SreResponsibilities,
            EmployeeRole.SoftwareEngineer => SoftwareEngineerResponsibilities,
            EmployeeRole.QAEngineer => QaEngineerResponsibilities,
            _ => throw new ArgumentOutOfRangeException(
                nameof(role),
                role,
                "Unsupported employee role.")
        };
    }

}
