using Organization.Contracts.Runtime;
using Organization.Domain.Employees;

namespace Organization.Application.Security;

public sealed class WorkspaceExecutionAuthorization(
    ResourceAuthorization resourceAuthorization,
    EmployeeDirectory directory)
{
    public const string PolicyVersion = "SEC-007-v1";

    public string? GetDenialReason(
        EmployeeExecutionSnapshot snapshot,
        WorkspaceCheckRequest? request,
        string trustedOperatorSubject)
    {
        if (request is null)
        {
            return "InvalidWorkspaceRequest";
        }

        if (!Enum.IsDefined(request.Operation))
        {
            return "WorkspaceOperationNotAllowlisted";
        }

        if (string.IsNullOrWhiteSpace(
                trustedOperatorSubject))
        {
            return "TrustedOperatorUnavailable";
        }

        EmployeeCapability? capability =
            request.Operation switch
            {
                WorkspaceCheckOperation.BuildImplementation
                    when snapshot.RegisteredAgentKey ==
                        "SoftwareEngineer"
                    => EmployeeCapability
                        .RunImplementationChecks,

                WorkspaceCheckOperation.TestImplementation
                    when snapshot.RegisteredAgentKey ==
                        "SoftwareEngineer"
                    => EmployeeCapability
                        .RunImplementationChecks,

                WorkspaceCheckOperation.RunIndependentValidation
                    when snapshot.RegisteredAgentKey ==
                        "QAEngineer"
                    => EmployeeCapability
                        .RunIndependentValidationChecks,

                _ => null
            };

        if (capability is null)
        {
            return "WorkspaceRoleOperationDenied";
        }

        var resourceRequest = new ResourceReadRequest(
            ResourceReadOperation.ReadWorkspaceRevision,
            request.WorkspaceId,
            request.Revision);

        var resourceDenial =
            resourceAuthorization.GetDenialReason(
                snapshot,
                resourceRequest,
                trustedOperatorSubject);

        if (resourceDenial is not null)
        {
            return resourceDenial;
        }

        if (!EmployeeCapabilityPolicy.IsEligible(
                directory,
                snapshot.OrganizationId,
                snapshot.EmployeeId,
                snapshot.RegisteredAgentKey,
                capability.Value))
        {
            return "WorkspaceExecutionCapabilityDenied";
        }

        return null;
    }
}