using Organization.Application.Interfaces.Employees;
using Organization.Domain.Employees;

namespace AgentEvaluationTests.Infrastructure;

internal sealed class SyntheticEmployeeDirectoryStore
    : IEmployeeDirectoryStore
{
    public EmployeeDirectory Load() =>
        new(
            "synthetic-organization",
            [
                CreateEmployee(
                    "synthetic-employee-cto",
                    EmployeeRole.CTO),

                CreateEmployee(
                    "synthetic-employee-sre",
                    EmployeeRole.SRE),

                CreateEmployee(
                    "synthetic-employee-software",
                    EmployeeRole.SoftwareEngineer),

                CreateEmployee(
                    "synthetic-employee-qa",
                    EmployeeRole.QAEngineer)
            ]);

    private static Employee CreateEmployee(
        string id,
        EmployeeRole role) =>
        new(id, role, true, CapabilitiesFor(role));

    internal static EmployeeCapability[] CapabilitiesFor(
        EmployeeRole role)
    {
        EmployeeCapability[] common =
        [
            EmployeeCapability.ReadAssignedContext,
            EmployeeCapability.ReadAssignedEvidence,
            EmployeeCapability.RequestEscalation
        ];

        return role switch
        {
            EmployeeRole.CTO =>
            [
                .. common,
                EmployeeCapability.ClassifyIncident,
                EmployeeCapability.ProposeAssignments,
                EmployeeCapability.AssessReleaseReadiness
            ],

            EmployeeRole.SRE =>
            [
                .. common,
                EmployeeCapability.ReadWebsiteDiagnostics,
                EmployeeCapability.ReportIncidentFindings
            ],

            EmployeeRole.SoftwareEngineer =>
            [
                .. common,
                EmployeeCapability.ReadApprovedRepositoryRevision,
                EmployeeCapability.ProposeRemediation,
                EmployeeCapability.ApplyIsolatedRemediation,
                EmployeeCapability.RunImplementationChecks
            ],

            EmployeeRole.QAEngineer =>
            [
                .. common,
                EmployeeCapability.ReadApprovedRepositoryRevision,
                EmployeeCapability.ReviewCandidateDiff,
                EmployeeCapability.RunIndependentValidationChecks,
                EmployeeCapability.RecordValidationEvidence
            ],

            _ => throw new ArgumentOutOfRangeException(
                nameof(role))
        };
    }
}