using System.Collections.Immutable;
using Organization.Domain.Security;

namespace Organization.Domain.WorkItems;

public enum WorkAssessmentDisposition
{
    Blocked = 1,
    Rejected = 2,
    CriteriaSatisfied = 3
}

public enum CriterionVerificationOutcome
{
    Unverified = 0,
    Passed = 1,
    Failed = 2
}

public sealed record CriterionEvidence(
    Guid AssignmentId,
    int CriterionIndex,
    string CriterionText,
    CriterionVerificationOutcome Outcome);

public sealed record IndependentQaEvidence(
    HumanApprovalTarget Target,
    Guid QaAssignmentId,
    string QaEmployeeId,
    string QaWorkspaceId,
    Guid ValidationInvocationId,
    int ValidationExitCode,
    ImmutableArray<CriterionEvidence> Criteria);

public sealed record WorkAssessmentResult(
    HumanApprovalTarget? Target,
    WorkAssessmentDisposition Disposition,
    string Reason,
    Guid? QaAssignmentId,
    Guid? ValidationInvocationId,
    string PolicyVersion);