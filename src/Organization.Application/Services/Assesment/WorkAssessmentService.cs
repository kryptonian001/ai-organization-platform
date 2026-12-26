using Organization.Application.Interfaces.Assessment;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.Security;
using Organization.Domain.WorkItems;

namespace Organization.Application.Services.Assessment;

public sealed class WorkAssessmentService(
    EmployeeDirectory directory,
    IExecutionLifecycleStore lifecycleStore,
    ApprovedPilotResources approvedResources,
    IToolAuditEvidenceReader auditReader,
    string trustedOperatorSubject,
    IIndependentQaEvidenceReader? qaEvidenceReader = null)
{
    public const string PolicyVersion = "CTO-005-v1";

    public WorkAssessmentResult Assess(
        HumanApprovalTarget? target)
    {
        WorkAssessmentResult Decide(
            WorkAssessmentDisposition disposition,
            string reason,
            Guid? qaAssignmentId = null,
            Guid? invocationId = null)
        {
            return new WorkAssessmentResult(
                target,
                disposition,
                reason,
                qaAssignmentId,
                invocationId,
                PolicyVersion);
        }

        if (target is null || !target.IsValid())
        {
            return Decide(
                WorkAssessmentDisposition.Rejected,
                "InvalidAssessmentTarget");
        }

        var scope = approvedResources.Scope;

        if (scope is null)
        {
            return Decide(
                WorkAssessmentDisposition.Blocked,
                "AssessmentResourceAuthorityUnavailable");
        }

        if (target.OrganizationId != directory.OrganizationId ||
            target.OrganizationId != scope.OrganizationId ||
            target.RepositoryId != scope.RepositoryId ||
            target.BaseRevision != scope.RepositoryRevision)
        {
            return Decide(
                WorkAssessmentDisposition.Rejected,
                "AssessmentResourceScopeMismatch");
        }

        if (target.BaseRevision == target.CandidateRevision)
        {
            return Decide(
                WorkAssessmentDisposition.Rejected,
                "RemediationCandidateUnchanged");
        }

        var snapshot = lifecycleStore.GetWorkItem(
            target.ExecutionId);

        if (snapshot is null ||
            snapshot.Work.Id != target.ExecutionId ||
            snapshot.Execution.State.ExecutionId != target.ExecutionId ||
            snapshot.Execution.State.Status !=
                ExecutionLifecycleStatus.Completed ||
            snapshot.Execution.Purpose !=
                AdvisoryExecutionPurpose.Delegation ||
            snapshot.Execution.InitiatingPrincipal !=
                trustedOperatorSubject ||
            string.IsNullOrWhiteSpace(trustedOperatorSubject))
        {
            return Decide(
                WorkAssessmentDisposition.Blocked,
                "CompletedTrustedWorkRequired");
        }

        if (snapshot.Work.OrganizationId != target.OrganizationId ||
            snapshot.Work.ResourceScope != scope)
        {
            return Decide(
                WorkAssessmentDisposition.Rejected,
                "AssessmentWorkScopeMismatch");
        }

        var assignments = snapshot.Work.Assignments;

        if (!snapshot.Work.PlanRecorded ||
            assignments.IsDefaultOrEmpty ||
            assignments.Any(assignment =>
                assignment.Status != WorkAssignmentStatus.Completed))
        {
            return Decide(
                WorkAssessmentDisposition.Blocked,
                "AssessmentAssignmentsIncomplete");
        }

        var cto = directory.Employees.SingleOrDefault(
            employee =>
                employee.Role == EmployeeRole.CTO &&
                employee.IsActive);

        var qa = directory.Employees.SingleOrDefault(
            employee =>
                employee.Role == EmployeeRole.QAEngineer &&
                employee.IsActive);

        if (cto is null || qa is null ||
            !EmployeeCapabilityPolicy.IsEligible(
                directory,
                target.OrganizationId,
                cto.Id,
                cto.AgentKey,
                EmployeeCapability.AssessReleaseReadiness) ||
            !EmployeeCapabilityPolicy.IsEligible(
                directory,
                target.OrganizationId,
                qa.Id,
                qa.AgentKey,
                EmployeeCapability.RecordValidationEvidence))
        {
            return Decide(
                WorkAssessmentDisposition.Blocked,
                "AssessmentEmployeeAuthorityUnavailable");
        }

        if (assignments.Any(assignment =>
            assignment.AssignedByEmployeeId != cto.Id ||
            !directory.Employees.Any(employee =>
                employee.IsActive &&
                employee.Id == assignment.EmployeeId &&
                employee.AgentKey == assignment.AgentKey)))
        {
            return Decide(
                WorkAssessmentDisposition.Rejected,
                "AssessmentEmployeeBindingMismatch");
        }

        var finalEngineer = assignments
            .Where(assignment =>
                assignment.AgentKey == "SoftwareEngineer")
            .OrderBy(assignment => assignment.Sequence)
            .LastOrDefault();

        var finalQa = assignments
            .Where(assignment =>
                assignment.AgentKey == "QAEngineer")
            .OrderBy(assignment => assignment.Sequence)
            .LastOrDefault();

        if (finalEngineer is null ||
            finalQa is null ||
            finalQa.EmployeeId != qa.Id ||
            finalQa.Sequence <= finalEngineer.Sequence)
        {
            return Decide(
                WorkAssessmentDisposition.Blocked,
                "IndependentFinalQaRequired");
        }

        if (qaEvidenceReader is null)
        {
            return Decide(
                WorkAssessmentDisposition.Blocked,
                "IndependentQaEvidenceReaderUnavailable",
                finalQa.AssignmentId);
        }

        IndependentQaEvidence? evidence;

        try
        {
            evidence = qaEvidenceReader.GetVerifiedEvidence(
                target.ExecutionId,
                finalQa.AssignmentId);
        }
        catch
        {
            return Decide(
                WorkAssessmentDisposition.Blocked,
                "IndependentQaEvidenceUnavailable",
                finalQa.AssignmentId);
        }

        if (evidence is null)
        {
            return Decide(
                WorkAssessmentDisposition.Blocked,
                "IndependentQaEvidenceMissing",
                finalQa.AssignmentId);
        }

        if (evidence.Target != target ||
            evidence.QaAssignmentId != finalQa.AssignmentId ||
            evidence.QaEmployeeId != qa.Id ||
            evidence.QaWorkspaceId != scope.QaWorkspaceId ||
            evidence.ValidationInvocationId == Guid.Empty)
        {
            return Decide(
                WorkAssessmentDisposition.Rejected,
                "IndependentQaEvidenceBindingMismatch",
                finalQa.AssignmentId);
        }

        if (evidence.ValidationExitCode != 0)
        {
            return Decide(
                WorkAssessmentDisposition.Rejected,
                "IndependentQaValidationFailed",
                finalQa.AssignmentId,
                evidence.ValidationInvocationId);
        }

        if (!HasValidationAudit(evidence))
        {
            return Decide(
                WorkAssessmentDisposition.Blocked,
                "IndependentQaAuditUnavailable",
                finalQa.AssignmentId,
                evidence.ValidationInvocationId);
        }

        var assessment = WorkAssessmentPolicy.EvaluateCriteria(
            assignments,
            evidence.Criteria);

        return Decide(
            assessment.Disposition,
            assessment.Reason,
            finalQa.AssignmentId,
            evidence.ValidationInvocationId);
    }

    private bool HasValidationAudit(
        IndependentQaEvidence evidence)
    {
        try
        {
            var snapshot = auditReader.GetEvidence();

            if (!ToolAuditEvidenceIntegrity.Verify(snapshot))
            {
                return false;
            }

            var entries = snapshot.Entries
                .Where(item =>
                    item.Entry.InvocationId ==
                        evidence.ValidationInvocationId)
                .Select(item => item.Entry)
                .ToArray();

            return entries.Length == 2 &&
                   entries[0].Outcome == ToolAuditOutcome.Authorized &&
                   entries[0].Reason == "WorkspacePolicyAllowed" &&
                   entries[1].Outcome == ToolAuditOutcome.Completed &&
                   entries[1].Reason == "WorkspaceCheckCompleted" &&
                   entries.All(entry =>
                       entry.OrganizationId ==
                           evidence.Target.OrganizationId &&
                       entry.EmployeeId == evidence.QaEmployeeId &&
                       entry.AgentKey == "QAEngineer" &&
                       entry.ExecutionId == evidence.Target.ExecutionId &&
                       entry.AssignmentId == evidence.QaAssignmentId &&
                       entry.ResourceId == evidence.QaWorkspaceId &&
                       entry.ToolName ==
                           WorkspaceCheckOperation
                               .RunIndependentValidation.ToString() &&
                       entry.PolicyVersion ==
                           WorkspaceExecutionAuthorization.PolicyVersion);
        }
        catch
        {
            return false;
        }
    }
}