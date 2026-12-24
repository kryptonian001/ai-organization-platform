using Organization.Application.Interfaces.Runtime;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.WorkItems;

namespace Organization.Application.Security;

public sealed class CtoToolAuthorization(
    EmployeeDirectory directory,
    IExecutionLifecycleStore lifecycleStore)
{
    public const string PolicyVersion = "SEC-TOOL-001-v1";

    public string? GetDenialReason(
        EmployeeExecutionSnapshot snapshot,
        string toolName,
        string? targetRole,
        string trustedOperatorSubject)
    {
        if (toolName is not
            ("GetOrganizationInformation" or
             "GetEmployeeInformation"))
        {
            return "ToolNotAllowlisted";
        }

        if (!StringComparer.Ordinal.Equals(
                snapshot.RegisteredAgentKey,
                "CTO"))
        {
            return "ToolNotPermittedForEmployee";
        }

        if (!EmployeeCapabilityPolicy.IsEligible(
                directory,
                snapshot.OrganizationId,
                snapshot.EmployeeId,
                snapshot.RegisteredAgentKey,
                EmployeeCapability.ReadAssignedContext))
        {
            return "EmployeeCapabilityDenied";
        }

        if (snapshot.ExecutionId is not Guid executionId ||
            executionId == Guid.Empty)
        {
            return "ExecutionRequired";
        }

        if (!StringComparer.Ordinal.Equals(
                snapshot.InitiatingPrincipal,
                trustedOperatorSubject))
        {
            return "UntrustedExecutionOrigin";
        }

        if (snapshot.AssignmentId is not null)
        {
            return "UnexpectedCtoAssignment";
        }

        var work = lifecycleStore.GetWorkItem(executionId);

        if (work is null)
        {
            return "UnknownExecution";
        }

        if (work.Execution.State.Status !=
                ExecutionLifecycleStatus.Running ||
            work.Execution.Purpose != snapshot.Purpose ||
            !StringComparer.Ordinal.Equals(
                work.Execution.InitiatingPrincipal,
                trustedOperatorSubject) ||
            !StringComparer.Ordinal.Equals(
                work.Work.OrganizationId,
                snapshot.OrganizationId))
        {
            return "ExecutionNotAuthorized";
        }

        if (snapshot.Purpose ==
            AdvisoryExecutionPurpose.Delegation)
        {
            if (work.Work.PlanRecorded)
            {
                var remaining = work.Work.Assignments
                    .SkipWhile(a =>
                        a.Status ==
                        WorkAssignmentStatus.Completed)
                    .ToArray();

                var finalAssessmentAllowed =
                    remaining.Length == 0 ||
                    (
                        remaining[0].Status ==
                            WorkAssignmentStatus.Failed &&
                        remaining.Skip(1).All(a =>
                            a.Status ==
                            WorkAssignmentStatus.Planned)
                    );

                if (!finalAssessmentAllowed)
                {
                    return "CtoExecutionPhaseDenied";
                }
            }
        }
        else if (snapshot.Purpose !=
                 AdvisoryExecutionPurpose.IncidentInvestigation)
        {
            return "UnsupportedExecutionPurpose";
        }

        if (toolName == "GetEmployeeInformation")
        {
            if (targetRole is not
                ("CTO" or "SRE" or
                 "SoftwareEngineer" or "QAEngineer"))
            {
                return "ResourceNotAllowlisted";
            }
        }
        else if (targetRole is not null)
        {
            return "InvalidToolArguments";
        }

        return null;
    }
}