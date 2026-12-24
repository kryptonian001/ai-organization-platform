using Organization.Application.Interfaces.Runtime;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.WorkItems;

namespace Organization.Application.Security;

public sealed class ResourceAuthorization(
    EmployeeDirectory directory,
    IExecutionLifecycleStore lifecycleStore,
    ApprovedPilotResources approvedResources)
{
    public const string PolicyVersion = "SEC-002-v1";

    public string? GetDenialReason(
        EmployeeExecutionSnapshot snapshot,
        ResourceReadRequest request,
        string trustedOperatorSubject)
    {
        if (!Enum.IsDefined(request.Operation))
        {
            return "OperationNotAllowlisted";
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

        var work = lifecycleStore.GetWorkItem(executionId);

        if (work is null ||
            work.Execution.State.Status !=
                ExecutionLifecycleStatus.Running ||
            work.Execution.Purpose !=
                AdvisoryExecutionPurpose.Delegation ||
            snapshot.Purpose !=
                AdvisoryExecutionPurpose.Delegation ||
            work.Execution.InitiatingPrincipal !=
                trustedOperatorSubject ||
            work.Work.OrganizationId !=
                snapshot.OrganizationId)
        {
            return "ExecutionNotAuthorized";
        }

        if (snapshot.AssignmentId is not Guid assignmentId ||
            assignmentId == Guid.Empty)
        {
            return "AssignmentRequired";
        }

        var assignment = work.Work.Assignments
            .SingleOrDefault(a =>
                a.AssignmentId == assignmentId);

        if (assignment is null ||
            assignment.Status !=
                WorkAssignmentStatus.Running ||
            assignment.EmployeeId != snapshot.EmployeeId ||
            assignment.AgentKey != snapshot.RegisteredAgentKey)
        {
            return "AssignmentNotAuthorized";
        }

        var scope = work.Work.ResourceScope;

        if (scope is null ||
            approvedResources.Scope is null)
        {
            return "ResourceAuthorityUnavailable";
        }

        if (scope != approvedResources.Scope ||
            scope.OrganizationId != snapshot.OrganizationId)
        {
            return "ResourceScopeMismatch";
        }

        EmployeeCapability? capability =
            request.Operation switch
            {
                ResourceReadOperation.ReadWebsiteDiagnostics
                    when snapshot.RegisteredAgentKey == "SRE"
                    => EmployeeCapability.ReadWebsiteDiagnostics,

                ResourceReadOperation.ReadRepositoryRevision
                    when snapshot.RegisteredAgentKey is
                        "SoftwareEngineer" or "QAEngineer"
                    => EmployeeCapability
                        .ReadApprovedRepositoryRevision,

                ResourceReadOperation.ReadWorkspaceRevision
                    when snapshot.RegisteredAgentKey ==
                        "SoftwareEngineer"
                    => EmployeeCapability
                        .ReadApprovedRepositoryRevision,

                ResourceReadOperation.ReadWorkspaceRevision
                    when snapshot.RegisteredAgentKey ==
                        "QAEngineer"
                    => EmployeeCapability.ReviewCandidateDiff,

                _ => null
            };

        if (capability is null ||
            !EmployeeCapabilityPolicy.IsEligible(
                directory,
                snapshot.OrganizationId,
                snapshot.EmployeeId,
                snapshot.RegisteredAgentKey,
                capability.Value))
        {
            return "EmployeeCapabilityDenied";
        }

        var expectedResourceId = request.Operation switch
        {
            ResourceReadOperation.ReadWebsiteDiagnostics =>
                scope.WebsiteId,

            ResourceReadOperation.ReadRepositoryRevision =>
                scope.RepositoryId,

            ResourceReadOperation.ReadWorkspaceRevision
                when snapshot.RegisteredAgentKey ==
                    "SoftwareEngineer"
                => scope.EngineerWorkspaceId,

            ResourceReadOperation.ReadWorkspaceRevision
                when snapshot.RegisteredAgentKey ==
                    "QAEngineer"
                => scope.QaWorkspaceId,

            _ => null
        };

        if (expectedResourceId is null ||
            !StringComparer.Ordinal.Equals(
                expectedResourceId,
                request.ResourceId))
        {
            return "ResourceNotAllowlisted";
        }

        if (request.Operation ==
            ResourceReadOperation.ReadWebsiteDiagnostics)
        {
            if (request.Revision is not null)
            {
                return "UnexpectedRevision";
            }
        }
        else if (!StringComparer.Ordinal.Equals(
                     scope.RepositoryRevision,
                     request.Revision))
        {
            return "RevisionMismatch";
        }

        return null;
    }
}