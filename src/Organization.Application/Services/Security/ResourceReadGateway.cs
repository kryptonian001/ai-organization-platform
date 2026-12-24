using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Contracts.Runtime;

namespace Organization.Application.Services.Security;

public sealed class ResourceReadGateway(
    IEmployeeExecutionContext employeeContext,
    ResourceAuthorization authorization,
    IToolAuditJournal journal,
    TimeProvider timeProvider,
    string trustedOperatorSubject,
    IResourceReadTerminal? terminal = null)
{
    public async Task<string> ReadAsync(
        ResourceReadRequest request,
        CancellationToken cancellationToken = default)
    {
        var invocationId = Guid.NewGuid();

        EmployeeExecutionSnapshot? snapshot = null;
        string? authorizedResourceId = null;

        var operationName =
            request is not null &&
            Enum.IsDefined(request.Operation)
                ? request.Operation.ToString()
                : "UnknownResourceOperation";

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
                    authorizedResourceId,
                    outcome,
                    reason,
                    ResourceAuthorization.PolicyVersion));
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
                "InvocationCancelled");

            throw;
        }
        catch
        {
            Record(
                ToolAuditOutcome.Denied,
                "EmployeeContextUnavailable");

            throw new InvalidOperationException(
                "Resource authorization denied.");
        }

        if (request is null)
        {
            Record(
                ToolAuditOutcome.Denied,
                "InvalidResourceRequest");

            throw new InvalidOperationException(
                "Resource authorization denied.");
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
            Record(
                ToolAuditOutcome.Denied,
                "ResourcePolicyUnavailable");

            throw;
        }

        if (denial is not null)
        {
            Record(ToolAuditOutcome.Denied, denial);

            throw new InvalidOperationException(
                "Resource authorization denied.");
        }

        authorizedResourceId = request.ResourceId;

        if (terminal is null)
        {
            Record(
                ToolAuditOutcome.Denied,
                "ResourceAdapterUnavailable");

            throw new InvalidOperationException(
                "No authorized resource adapter is available.");
        }

        // Audit must succeed before dispatch.
        Record(
            ToolAuditOutcome.Authorized,
            "PolicyAllowed");

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            EnsureStillAuthorized(snapshot, request);

            var result = await terminal.ReadAsync(
                request,
                cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();

            EnsureStillAuthorized(snapshot, request);

            Record(
                ToolAuditOutcome.Completed,
                "ReadCompleted");

            return result;
        }
        catch (OperationCanceledException)
        {
            Record(
                ToolAuditOutcome.Cancelled,
                "InvocationCancelled");

            throw;
        }
        catch
        {
            Record(
                ToolAuditOutcome.Failed,
                "ResourceReadFailed");

            throw;
        }
    }

    private void EnsureStillAuthorized(
        EmployeeExecutionSnapshot originalSnapshot,
        ResourceReadRequest request)
    {
        var currentSnapshot = employeeContext.Capture();

        if (currentSnapshot != originalSnapshot ||
            authorization.GetDenialReason(
                currentSnapshot,
                request,
                trustedOperatorSubject) is not null)
        {
            throw new InvalidOperationException(
                "Resource authority is no longer valid.");
        }
    }
}
