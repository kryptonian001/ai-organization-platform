using System.Collections.Immutable;

using Organization.Application.Interfaces.Assessment;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;
using Organization.Domain.WorkItems;

namespace Organization.Application.Services.Security;

public sealed class IndependentQaService(
    IEmployeeExecutionContext employeeContext,
    IExecutionLifecycleStore lifecycleStore,
    EmployeeDirectory directory,
    ApprovedPilotResources approvedResources,
    ResourceAuthorization resourceAuthorization,
    WorkspaceExecutionAuthorization workspaceAuthorization,
    EngineeringWorkspaceService engineeringWorkspace,
    IToolAuditJournal journal,
    TimeProvider timeProvider,
    string trustedOperatorSubject,
    ApprovedEngineeringFile? approvedFile = null,
    ICandidateValidationTerminal? terminal = null)
    : IIndependentQaEvidenceReader
{
    public const string PolicyVersion = "QA-001-v1";

    private const int MaximumRecords = 32;

    private readonly object _sync = new();

    private readonly Dictionary<
        (Guid ExecutionId, Guid AssignmentId),
        CandidateValidationRecord> _records = [];

    private readonly HashSet<
        (Guid ExecutionId, Guid AssignmentId)> _inFlight = [];

    public bool IsConfigured =>
        approvedResources.Scope is not null &&
        approvedFile is not null &&
        approvedFile.Scope == approvedResources.Scope &&
        terminal is not null;

    public EngineeringCandidate ReadCandidate(
        bool validArguments,
        CancellationToken cancellationToken)
    {
        return AuditBinding(
            "ReadIndependentCandidate",
            validArguments,
            forValidation: false,
            cancellationToken).Candidate;
    }

    public async Task<IndependentQaEvidence> ValidateAsync(
        bool validArguments,
        CancellationToken cancellationToken)
    {
        var binding = AuditBinding(
            "PrepareIndependentValidation",
            validArguments,
            forValidation: true,
            cancellationToken);

        var key = (
            binding.Candidate.Data.ExecutionId,
            binding.Employee.AssignmentId!.Value);

        lock (_sync)
        {
            if (_records.ContainsKey(key) ||
                _records.Count + _inFlight.Count >=
                    MaximumRecords ||
                !_inFlight.Add(key))
            {
                throw new InvalidOperationException(
                    "QA validation capacity unavailable.");
            }
        }

        try
        {
            EnsureStillAuthorized(binding, true);

            var adapter = new CandidateValidationAdapter(
                terminal!,
                binding.Employee,
                binding.Request,
                binding.Candidate,
                binding.Criteria);

            var gateway = new WorkspaceExecutionGateway(
                employeeContext,
                workspaceAuthorization,
                journal,
                timeProvider,
                trustedOperatorSubject,
                adapter);

            var result = await gateway.ExecuteAsync(
                binding.Request,
                cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();

            EnsureStillAuthorized(binding, true);

            var receipt = adapter.Receipt;

            if (receipt is null ||
                receipt.Evidence.ValidationExitCode !=
                    result.ExitCode ||
                receipt.Evidence.Target.EvidenceSha256 !=
                    result.EvidenceSha256)
            {
                throw new InvalidOperationException(
                    "QA receipt verification failed.");
            }

            lock (_sync)
            {
                cancellationToken
                    .ThrowIfCancellationRequested();

                _records.Add(key, receipt);
            }

            return receipt.Evidence;
        }
        finally
        {
            lock (_sync)
            {
                _inFlight.Remove(key);
            }
        }
    }

    public IndependentQaEvidence? GetVerifiedEvidence(
        Guid executionId,
        Guid qaAssignmentId)
    {
        return FindRecord(
            executionId,
            qaAssignmentId)?.Evidence;
    }

    // Trusted in-process evidence access only.
    // Never expose this method directly as an AI tool.
    public CandidateValidationRecord? FindRecord(
        Guid executionId,
        Guid qaAssignmentId)
    {
        lock (_sync)
        {
            return _records.GetValueOrDefault(
                (executionId, qaAssignmentId));
        }
    }

    private QaBinding RequireBinding(
        EmployeeExecutionSnapshot employee,
        bool forValidation)
    {
        var scope = approvedResources.Scope;

        if (!IsConfigured ||
            scope is null ||
            employee.RegisteredAgentKey != "QAEngineer" ||
            employee.ExecutionId is not Guid executionId ||
            employee.AssignmentId is not Guid qaAssignmentId)
        {
            throw new InvalidOperationException(
                "QA authority unavailable.");
        }

        var request = new WorkspaceCheckRequest(
            WorkspaceCheckOperation.RunIndependentValidation,
            scope.QaWorkspaceId,
            scope.RepositoryRevision);

        var denial = resourceAuthorization.GetDenialReason(
            employee,
            new ResourceReadRequest(
                ResourceReadOperation.ReadWorkspaceRevision,
                scope.QaWorkspaceId,
                scope.RepositoryRevision),
            trustedOperatorSubject);

        if (denial is not null)
        {
            throw new InvalidOperationException(
                "QA resource authorization denied.");
        }

        if (forValidation &&
            (workspaceAuthorization.GetDenialReason(
                employee,
                request,
                trustedOperatorSubject) is not null ||
             !EmployeeCapabilityPolicy.IsEligible(
                directory,
                employee.OrganizationId,
                employee.EmployeeId,
                employee.RegisteredAgentKey,
                EmployeeCapability.RecordValidationEvidence)))
        {
            throw new InvalidOperationException(
                "QA validation capability denied.");
        }

        var work = lifecycleStore.GetWorkItem(executionId);

        var candidate =
            engineeringWorkspace.FindCandidate(executionId);

        if (work is null || candidate is null)
        {
            throw new InvalidOperationException(
                "Remediation candidate unavailable.");
        }

        var assignments = work.Work.Assignments;

        var finalEngineer = assignments
            .Where(a => a.AgentKey == "SoftwareEngineer")
            .OrderBy(a => a.Sequence)
            .LastOrDefault();

        var finalQa = assignments
            .Where(a => a.AgentKey == "QAEngineer")
            .OrderBy(a => a.Sequence)
            .LastOrDefault();

        var engineer = directory.Employees.SingleOrDefault(
            e => e.Role == EmployeeRole.SoftwareEngineer &&
                 e.IsActive);

        var cto = directory.Employees.SingleOrDefault(
            e => e.Role == EmployeeRole.CTO &&
                 e.IsActive);

        if (finalEngineer is null ||
            finalQa is null ||
            engineer is null ||
            cto is null ||
            finalEngineer.Status !=
                WorkAssignmentStatus.Completed ||
            finalQa.AssignmentId != qaAssignmentId ||
            finalQa.EmployeeId != employee.EmployeeId ||
            finalQa.Sequence <= finalEngineer.Sequence ||
            finalEngineer.EmployeeId != engineer.Id ||
            finalEngineer.AssignedByEmployeeId != cto.Id ||
            finalQa.AssignedByEmployeeId != cto.Id ||
            candidate.Data.AssignmentId !=
                finalEngineer.AssignmentId ||
            candidate.Data.EmployeeId != engineer.Id ||
            candidate.Data.ExecutionId != executionId)
        {
            throw new InvalidOperationException(
                "Independent QA assignment binding denied.");
        }

        // Reconstruct only from the trusted approved source
        // and the retained engineering replacement.
        var reconstructed = EngineeringCandidatePolicy.Create(
            approvedFile!,
            new EngineeringReplacement(
                candidate.Data.BeforeSha256,
                candidate.Data.RemovedText,
                candidate.Data.InsertedText),
            candidate.Data.InvocationId,
            executionId,
            finalEngineer.AssignmentId,
            engineer.Id);

        if (reconstructed != candidate)
        {
            throw new InvalidOperationException(
                "Remediation candidate integrity failed.");
        }

        var criteria = assignments
            .SelectMany(assignment =>
                assignment.AcceptanceCriteria.Select(
                    (criterion, index) =>
                        new CriterionEvidence(
                            assignment.AssignmentId,
                            index,
                            criterion,
                            CriterionVerificationOutcome
                                .Unverified)))
            .ToImmutableArray();

        if (criteria.IsDefaultOrEmpty)
        {
            throw new InvalidOperationException(
                "Required validation criteria unavailable.");
        }

        return new QaBinding(
            employee,
            candidate,
            request,
            criteria);
    }

    private void EnsureStillAuthorized(
        QaBinding original,
        bool forValidation)
    {
        var current = RequireBinding(
            employeeContext.Capture(),
            forValidation);

        if (current.Employee != original.Employee ||
            current.Candidate != original.Candidate ||
            current.Request != original.Request ||
            !current.Criteria.SequenceEqual(
                original.Criteria))
        {
            throw new InvalidOperationException(
                "QA authorization changed.");
        }
    }

    private QaBinding AuditBinding(
        string operation,
        bool validArguments,
        bool forValidation,
        CancellationToken cancellationToken)
    {
        var invocationId = Guid.NewGuid();

        EmployeeExecutionSnapshot? employee = null;

        string? workspaceId = null;

        void Record(
            ToolAuditOutcome outcome,
            string reason)
        {
            journal.Append(new ToolAuditEntry(
                invocationId,
                timeProvider.GetUtcNow(),
                employee?.OrganizationId,
                employee?.EmployeeId,
                employee?.RegisteredAgentKey,
                employee?.ExecutionId,
                employee?.AssignmentId,
                operation,
                workspaceId,
                outcome,
                reason,
                PolicyVersion));
        }

        QaBinding binding;

        try
        {
            cancellationToken
                .ThrowIfCancellationRequested();

            employee = employeeContext.Capture();

            if (!validArguments)
            {
                throw new InvalidOperationException(
                    "Invalid QA arguments.");
            }

            binding = RequireBinding(
                employee,
                forValidation);

            workspaceId = binding.Request.WorkspaceId;
        }
        catch (OperationCanceledException)
        {
            Record(
                ToolAuditOutcome.Cancelled,
                "QaInvocationCancelled");

            throw;
        }
        catch
        {
            Record(
                ToolAuditOutcome.Denied,
                "QaAuthorizationDenied");

            throw new InvalidOperationException(
                "QA authorization denied.");
        }

        Record(
            ToolAuditOutcome.Authorized,
            "QaPolicyAllowed");

        try
        {
            EnsureStillAuthorized(
                binding,
                forValidation);

            cancellationToken
                .ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            Record(
                ToolAuditOutcome.Cancelled,
                "QaInvocationCancelled");

            throw;
        }
        catch
        {
            Record(
                ToolAuditOutcome.Failed,
                "QaAuthorityChanged");

            throw;
        }

        Record(
            ToolAuditOutcome.Completed,
            forValidation
                ? "QaPreflightCompleted"
                : "CandidateReviewCompleted");

        return binding;
    }

    private sealed record QaBinding(
        EmployeeExecutionSnapshot Employee,
        EngineeringCandidate Candidate,
        WorkspaceCheckRequest Request,
        ImmutableArray<CriterionEvidence> Criteria);
}