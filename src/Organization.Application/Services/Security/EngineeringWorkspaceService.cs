using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;
using Organization.Domain.WorkItems;

namespace Organization.Application.Services.Security;

public sealed class EngineeringWorkspaceService(
    IEmployeeExecutionContext employeeContext,
    ResourceAuthorization authorization,
    EmployeeDirectory directory,
    ApprovedPilotResources approvedResources,
    IToolAuditJournal journal,
    TimeProvider timeProvider,
    string trustedOperatorSubject,
    ApprovedEngineeringFile? approvedFile = null)
{
    public const string PolicyVersion = "ENG-001-v1";

    private const int MaximumRetainedCandidates = 32;

    private readonly object _sync = new();

    private readonly Dictionary<Guid, EngineeringCandidate>
        _candidates = [];

    public EngineeringFileView Read(
        bool validArguments,
        CancellationToken cancellationToken)
    {
        return Execute(
            "ReadApprovedEngineeringFile",
            isWrite: false,
            validArguments,
            (file, _, _) => new EngineeringFileView(
                file.Scope.RepositoryId,
                file.Scope.RepositoryRevision,
                file.RelativePath,
                file.Content,
                file.ContentSha256),
            publish: null,
            cancellationToken);
    }

    public EngineeringCandidate Apply(
        EngineeringReplacement? replacement,
        CancellationToken cancellationToken)
    {
        return Execute(
            "ApplyIsolatedRemediation",
            isWrite: true,
            validArguments: replacement is not null,
            (file, snapshot, invocationId) =>
            {
                var executionId =
                    snapshot.ExecutionId!.Value;

                if (_candidates.ContainsKey(executionId) ||
                    _candidates.Count >=
                        MaximumRetainedCandidates)
                {
                    throw new InvalidOperationException(
                        "Candidate capacity unavailable.");
                }

                return EngineeringCandidatePolicy.Create(
                    file,
                    replacement!,
                    invocationId,
                    executionId,
                    snapshot.AssignmentId!.Value,
                    snapshot.EmployeeId);
            },
            candidate => _candidates.Add(
                candidate.Data.ExecutionId,
                candidate),
            cancellationToken);
    }

    // Trusted in-process evidence retrieval.
    // Do not expose this directly as an agent tool.
    public EngineeringCandidate? FindCandidate(
        Guid executionId)
    {
        lock (_sync)
        {
            return _candidates.GetValueOrDefault(
                executionId);
        }
    }

    private T Execute<T>(
        string operation,
        bool isWrite,
        bool validArguments,
        Func<ApprovedEngineeringFile,
            EmployeeExecutionSnapshot, Guid, T> action,
        Action<T>? publish,
        CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            var invocationId = Guid.NewGuid();

            EmployeeExecutionSnapshot? snapshot = null;
            string? resourceId = null;

            void Record(
                ToolAuditOutcome outcome,
                string reason)
            {
                try
                {
                    journal.Append(new ToolAuditEntry(
                        invocationId,
                        timeProvider.GetUtcNow(),
                        snapshot?.OrganizationId,
                        snapshot?.EmployeeId,
                        snapshot?.RegisteredAgentKey,
                        snapshot?.ExecutionId,
                        snapshot?.AssignmentId,
                        operation,
                        resourceId,
                        outcome,
                        reason,
                        PolicyVersion));
                }
                catch
                {
                    throw new InvalidOperationException(
                        "Engineering audit unavailable.");
                }
            }

            try
            {
                cancellationToken
                    .ThrowIfCancellationRequested();

                snapshot = employeeContext.Capture();
            }
            catch (OperationCanceledException)
            {
                Record(
                    ToolAuditOutcome.Cancelled,
                    "EngineeringInvocationCancelled");

                throw;
            }
            catch
            {
                Record(
                    ToolAuditOutcome.Denied,
                    "EmployeeContextUnavailable");

                throw new InvalidOperationException(
                    "Engineering authorization denied.");
            }

            string? denial;

            try
            {
                denial = !validArguments
                    ? "InvalidEngineeringArguments"
                    : GetDenialReason(
                        snapshot,
                        approvedFile,
                        isWrite);
            }
            catch
            {
                denial = "EngineeringPolicyUnavailable";
            }

            if (denial is not null)
            {
                Record(ToolAuditOutcome.Denied, denial);

                throw new InvalidOperationException(
                    "Engineering authorization denied.");
            }

            var file = approvedFile!;

            resourceId = isWrite
                ? file.Scope.EngineerWorkspaceId
                : file.Scope.RepositoryId;

            Record(
                ToolAuditOutcome.Authorized,
                "EngineeringPolicyAllowed");

            void EnsureAuthority()
            {
                var current = employeeContext.Capture();

                if (current != snapshot ||
                    GetDenialReason(
                        current, file, isWrite) is not null)
                {
                    throw new InvalidOperationException(
                        "Engineering authority changed.");
                }
            }

            T result;

            try
            {
                cancellationToken
                    .ThrowIfCancellationRequested();

                EnsureAuthority();

                result = action(
                    file,
                    snapshot!,
                    invocationId);

                EnsureAuthority();

                cancellationToken
                    .ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException)
            {
                Record(
                    ToolAuditOutcome.Cancelled,
                    "EngineeringInvocationCancelled");

                throw;
            }
            catch
            {
                Record(
                    ToolAuditOutcome.Failed,
                    "EngineeringOperationFailed");

                throw new InvalidOperationException(
                    "Engineering operation failed.");
            }

            // Audit must succeed before candidate publication.
            Record(
                ToolAuditOutcome.Completed,
                isWrite
                    ? "CandidateCreated"
                    : "ApprovedSourceRead");

            publish?.Invoke(result);

            return result;
        }
    }

    private string? GetDenialReason(
        EmployeeExecutionSnapshot? snapshot,
        ApprovedEngineeringFile? file,
        bool isWrite)
    {
        if (snapshot is null ||
            snapshot.RegisteredAgentKey !=
                "SoftwareEngineer")
        {
            return "EngineeringRoleDenied";
        }

        if (file is null ||
            approvedResources.Scope is null ||
            file.Scope != approvedResources.Scope)
        {
            return "EngineeringAuthorityUnavailable";
        }

        var request = new ResourceReadRequest(
            isWrite
                ? ResourceReadOperation.ReadWorkspaceRevision
                : ResourceReadOperation.ReadRepositoryRevision,
            isWrite
                ? file.Scope.EngineerWorkspaceId
                : file.Scope.RepositoryId,
            file.Scope.RepositoryRevision);

        var denial = authorization.GetDenialReason(
            snapshot,
            request,
            trustedOperatorSubject);

        if (denial is not null)
        {
            return denial;
        }

        if (isWrite &&
            !EmployeeCapabilityPolicy.IsEligible(
                directory,
                snapshot.OrganizationId,
                snapshot.EmployeeId,
                snapshot.RegisteredAgentKey,
                EmployeeCapability.ApplyIsolatedRemediation))
        {
            return "RemediationCapabilityDenied";
        }

        return null;
    }
}