using System.Collections.Immutable;
using System.Text;
using System.Text.Json;

using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Contracts.Runtime;
using Organization.Domain.Security;
using Organization.Domain.WorkItems;

namespace Organization.Application.Services.Security;

public sealed class CandidateValidationAdapter(
    ICandidateValidationTerminal terminal,
    EmployeeExecutionSnapshot expectedEmployee,
    WorkspaceCheckRequest expectedRequest,
    EngineeringCandidate candidate,
    ImmutableArray<CriterionEvidence> requiredCriteria)
    : IWorkspaceCheckTerminal
{
    private int _used;

    public CandidateValidationRecord? Receipt
    {
        get;
        private set;
    }

    public async Task<WorkspaceCheckResult> ExecuteAsync(
        WorkspaceCheckPlan plan,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (Interlocked.Exchange(ref _used, 1) != 0 ||
            plan.InvocationId == Guid.Empty ||
            plan.Employee != expectedEmployee ||
            plan.Request != expectedRequest ||
            plan.Request.Operation !=
                WorkspaceCheckOperation.RunIndependentValidation)
        {
            throw new InvalidOperationException(
                "Candidate validation plan denied.");
        }

        var report = await terminal.ExecuteAsync(
            new CandidateValidationPlan(
                plan,
                candidate,
                requiredCriteria),
            cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        if (report is null ||
            report.ExitCode is < 0 or > 255 ||
            report.CandidateEvidenceSha256 !=
                candidate.EvidenceSha256 ||
            report.MaterializedContentSha256 !=
                candidate.Data.AfterSha256 ||
            !IsValidLog(report.ValidationLog) ||
            !HasMatchingCriteria(report.Criteria))
        {
            throw new InvalidOperationException(
                "Candidate validation evidence invalid.");
        }

        var evidenceDigest =
            EngineeringCandidatePolicy.HashText(
                JsonSerializer.Serialize(new
                {
                    plan.InvocationId,
                    plan.Employee.OrganizationId,
                    plan.Employee.EmployeeId,
                    plan.Employee.ExecutionId,
                    plan.Employee.AssignmentId,
                    plan.Request.WorkspaceId,
                    candidate.EvidenceSha256,
                    Report = report
                }));

        var target = new HumanApprovalTarget(
            HumanApprovalTarget.ReleaseHandoffAction,
            candidate.Data.OrganizationId,
            candidate.Data.ExecutionId,
            candidate.Data.RepositoryId,
            candidate.Data.BaseRevision,
            report.MaterializedRevision,
            evidenceDigest);

        if (!target.IsValid() ||
            target.BaseRevision ==
                target.CandidateRevision ||
            target.CandidateRevision ==
                candidate.Data.AfterSha256 ||
            target.CandidateRevision ==
                candidate.EvidenceSha256)
        {
            throw new InvalidOperationException(
                "Candidate revision evidence invalid.");
        }

        var evidence = new IndependentQaEvidence(
            target,
            expectedEmployee.AssignmentId!.Value,
            expectedEmployee.EmployeeId,
            plan.Request.WorkspaceId,
            plan.InvocationId,
            report.ExitCode,
            report.Criteria);

        Receipt = new CandidateValidationRecord(
            evidence,
            report);

        return new WorkspaceCheckResult(
            report.ExitCode,
            evidenceDigest);
    }

    private bool HasMatchingCriteria(
        ImmutableArray<CriterionEvidence> criteria)
    {
        if (criteria.IsDefaultOrEmpty ||
            requiredCriteria.IsDefaultOrEmpty ||
            criteria.Length != requiredCriteria.Length ||
            criteria.Any(item =>
                item is null ||
                !Enum.IsDefined(item.Outcome)))
        {
            return false;
        }

        return requiredCriteria.All(expected =>
            criteria.Count(actual =>
                actual.AssignmentId ==
                    expected.AssignmentId &&
                actual.CriterionIndex ==
                    expected.CriterionIndex &&
                StringComparer.Ordinal.Equals(
                    actual.CriterionText,
                    expected.CriterionText)) == 1);
    }

    private static bool IsValidLog(string? log)
    {
        if (string.IsNullOrWhiteSpace(log) ||
            log.Length > 65_536 ||
            log.Contains('\0'))
        {
            return false;
        }

        try
        {
            return new UTF8Encoding(false, true)
                .GetByteCount(log) <= 65_536;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }
}