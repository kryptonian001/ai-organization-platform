using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Contracts.Runtime;

namespace Organization.Application.Services.Security;

public sealed class WorkspaceExecutionGateway(
    IEmployeeExecutionContext employeeContext,
    WorkspaceExecutionAuthorization authorization,
    IToolAuditJournal journal,
    TimeProvider timeProvider,
    string trustedOperatorSubject,
    IWorkspaceCheckTerminal? terminal = null)
{
    public async Task<WorkspaceCheckResult> ExecuteAsync(
        WorkspaceCheckRequest? request,
        CancellationToken cancellationToken = default)
    {
        var invocationId = Guid.NewGuid();

        EmployeeExecutionSnapshot? snapshot = null;

        string? authorizedWorkspaceId = null;

        var operationName =
            request is not null &&
            Enum.IsDefined(request.Operation)
                ? request.Operation.ToString()
                : "UnknownWorkspaceOperation";

        void Record(
            ToolAuditOutcome outcome,
            string reason)
        {
            journal.Append(
                new ToolAuditEntry(
                    invocationId,
                    timeProvider.GetUtcNow(),
                    snapshot?.OrganizationId,
                    snapshot?.EmployeeId,
                    snapshot?.RegisteredAgentKey,
                    snapshot?.ExecutionId,
                    snapshot?.AssignmentId,
                    operationName,
                    authorizedWorkspaceId,
                    outcome,
                    reason,
                    WorkspaceExecutionAuthorization
                        .PolicyVersion));
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            snapshot = employeeContext.Capture();
        }
        catch (OperationCanceledException)
        {
            Record(
                ToolAuditOutcome.Cancelled,
                "WorkspaceInvocationCancelled");

            throw;
        }
        catch
        {
            Record(
                ToolAuditOutcome.Denied,
                "EmployeeContextUnavailable");

            throw new InvalidOperationException(
                "Workspace execution denied.");
        }

        string? denial;

        try
        {
            denial = authorization.GetDenialReason(
                snapshot,
                request,
                trustedOperatorSubject);
        }
        catch
        {
            denial = "WorkspacePolicyUnavailable";
        }

        if (denial is not null)
        {
            Record(
                ToolAuditOutcome.Denied,
                denial);

            throw new InvalidOperationException(
                "Workspace execution denied.");
        }

        authorizedWorkspaceId = request!.WorkspaceId;

        if (terminal is null)
        {
            Record(
                ToolAuditOutcome.Denied,
                "WorkspaceAdapterUnavailable");

            throw new InvalidOperationException(
                "No authorized workspace adapter is available.");
        }

        var plan = new WorkspaceCheckPlan(
            invocationId,
            snapshot,
            request);

        // Audit must succeed before terminal dispatch.
        Record(
            ToolAuditOutcome.Authorized,
            "WorkspacePolicyAllowed");

        using var deadline =
            new CancellationTokenSource(
                plan.Timeout,
                timeProvider);

        using var linkedCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                deadline.Token);

        var executionToken =
            linkedCancellation.Token;

        WorkspaceCheckResult? result;

        var failureReason =
            "WorkspaceAuthorityChangedBeforeDispatch";

        try
        {
            executionToken.ThrowIfCancellationRequested();

            EnsureStillAuthorized(snapshot, request);

            executionToken.ThrowIfCancellationRequested();

            failureReason = "WorkspaceTerminalFailed";

            result = await terminal.ExecuteAsync(
                    plan,
                    executionToken)
                .WaitAsync(executionToken);

            executionToken.ThrowIfCancellationRequested();

            failureReason =
                "WorkspaceAuthorityChangedAfterDispatch";

            EnsureStillAuthorized(snapshot, request);

            executionToken.ThrowIfCancellationRequested();

            failureReason = "WorkspaceResultInvalid";

            if (result is null || !result.IsValid())
            {
                throw new InvalidOperationException(
                    "Invalid workspace execution result.");
            }
        }
        catch (OperationCanceledException)
            when (executionToken.IsCancellationRequested)
        {
            Record(
                ToolAuditOutcome.Cancelled,

                cancellationToken.IsCancellationRequested
                    ? "WorkspaceInvocationCancelled"
                    : "WorkspaceDeadlineExceeded");

            throw;
        }
        catch
        {
            Record(
                ToolAuditOutcome.Failed,
                failureReason);

            throw new InvalidOperationException(
                "Workspace check failed.");
        }

        // Result delivery requires a successful terminal audit.
        Record(
            result.Succeeded
                ? ToolAuditOutcome.Completed
                : ToolAuditOutcome.Failed,

            result.Succeeded
                ? "WorkspaceCheckCompleted"
                : "WorkspaceCheckNonzeroExit");

        return result;
    }

    private void EnsureStillAuthorized(
        EmployeeExecutionSnapshot originalSnapshot,
        WorkspaceCheckRequest request)
    {
        var currentSnapshot =
            employeeContext.Capture();

        if (currentSnapshot != originalSnapshot ||
            authorization.GetDenialReason(
                currentSnapshot,
                request,
                trustedOperatorSubject) is not null)
        {
            throw new InvalidOperationException(
                "Workspace authority is no longer valid.");
        }
    }
}