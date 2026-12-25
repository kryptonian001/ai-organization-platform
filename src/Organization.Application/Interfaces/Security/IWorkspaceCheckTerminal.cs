using Organization.Application.Security;

namespace Organization.Application.Interfaces.Security;

public interface IWorkspaceCheckTerminal
{
    Task<WorkspaceCheckResult> ExecuteAsync(
        WorkspaceCheckPlan plan,
        CancellationToken cancellationToken);
}