using Organization.Application.Interfaces.Runtime;
using Organization.Contracts.Runtime;
using Organization.Domain.Executions;
using Organization.Domain.WorkItems;

namespace Agents.WebAPI.Security;

public sealed class OllamaExecutionAdmission(
    IEmployeeExecutionContext employeeContext,
    IExecutionLifecycleStore lifecycleStore)
{
    public Guid Authorize()
    {
        var snapshot = employeeContext.Capture();

        if (snapshot.ExecutionId is not Guid executionId ||
            executionId == Guid.Empty)
        {
            throw new InvalidOperationException(
                "An admitted execution is required.");
        }

        if (snapshot.InitiatingPrincipal !=
            LocalOperatorAuthenticationHandler.OperatorSubject)
        {
            throw new InvalidOperationException(
                "Trusted operator origin is required.");
        }

        var work = lifecycleStore.GetWorkItem(executionId);

        if (work is null ||
            work.Execution.State.Status !=
                ExecutionLifecycleStatus.Running ||
            work.Execution.InitiatingPrincipal !=
                snapshot.InitiatingPrincipal ||
            work.Execution.Purpose != snapshot.Purpose ||
            work.Work.OrganizationId != snapshot.OrganizationId)
        {
            throw new InvalidOperationException(
                "Execution is not authorized for local inference.");
        }

        if (snapshot.Purpose ==
            AdvisoryExecutionPurpose.Delegation)
        {
            ValidateDelegation(snapshot, work.Work);
        }
        else if (snapshot.Purpose ==
                 AdvisoryExecutionPurpose.IncidentInvestigation)
        {
            if (snapshot.AssignmentId is not null)
            {
                throw new InvalidOperationException(
                    "Unexpected incident workflow assignment.");
            }

            if (snapshot.RegisteredAgentKey is not
                ("CTO" or "SRE" or
                 "SoftwareEngineer" or "QAEngineer"))
            {
                throw new InvalidOperationException(
                    "Unauthorized incident workflow employee.");
            }
        }
        else
        {
            throw new InvalidOperationException(
                "Unsupported local execution purpose.");
        }

        return executionId;
    }

    private static void ValidateDelegation(
        EmployeeExecutionSnapshot snapshot,
        WorkItem work)
    {
        if (snapshot.AssignmentId is null)
        {
            var remainingAssignments = work.Assignments
                .SkipWhile(assignment =>
                    assignment.Status == WorkAssignmentStatus.Completed)
                .ToArray();

            var finalAssessmentAllowed =
                work.PlanRecorded &&
                (
                    remainingAssignments.Length == 0 ||
                    (
                        remainingAssignments[0].Status ==
                            WorkAssignmentStatus.Failed &&
                        remainingAssignments.Skip(1).All(assignment =>
                            assignment.Status == WorkAssignmentStatus.Planned)
                    )
                );

            if (snapshot.RegisteredAgentKey != "CTO" ||
                (work.PlanRecorded && !finalAssessmentAllowed))
            {
                throw new InvalidOperationException(
                    "Unauthorized CTO delegation request.");
            }

            return;
        }

        var assignment = work.Assignments.SingleOrDefault(
            a => a.AssignmentId == snapshot.AssignmentId);

        if (assignment is null ||
            assignment.Status != WorkAssignmentStatus.Running ||
            assignment.EmployeeId != snapshot.EmployeeId ||
            assignment.AgentKey != snapshot.RegisteredAgentKey)
        {
            throw new InvalidOperationException(
                "Employee assignment is not authorized.");
        }
    }
}