using Organization.Application.Security;

namespace Organization.Infrastructure.Security;

public sealed record DockerWorkspaceApproval(
    string OrganizationId,
    string EmployeeId,
    string WorkspaceId,
    string Revision,
    WorkspaceCheckOperation Operation,
    string ImageId)
{
    public bool IsValid()
    {
        return !string.IsNullOrWhiteSpace(OrganizationId) &&
               !string.IsNullOrWhiteSpace(EmployeeId) &&
               !string.IsNullOrWhiteSpace(WorkspaceId) &&
               !string.IsNullOrWhiteSpace(Revision) &&
               Enum.IsDefined(Operation) &&
               ImageId is { Length: 71 } &&
               ImageId.StartsWith(
                   "sha256:",
                   StringComparison.Ordinal) &&
               ImageId.Skip(7).All(c =>
                   c is >= '0' and <= '9' or
                        >= 'a' and <= 'f');
    }

    public bool Matches(WorkspaceCheckPlan plan)
    {
        return IsValid() &&
               plan.InvocationId != Guid.Empty &&
               OrganizationId == plan.Employee.OrganizationId &&
               EmployeeId == plan.Employee.EmployeeId &&
               WorkspaceId == plan.Request.WorkspaceId &&
               Revision == plan.Request.Revision &&
               Operation == plan.Request.Operation;
    }
}