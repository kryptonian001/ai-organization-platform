using System.Collections.Immutable;
using Organization.Domain.WorkItems;

namespace Organization.Application.Security;

public sealed record CandidateValidationPlan(
    WorkspaceCheckPlan Workspace,
    EngineeringCandidate Candidate,
    ImmutableArray<CriterionEvidence> RequiredCriteria);

public sealed record CandidateValidationReport(
    string MaterializedRevision,
    string CandidateEvidenceSha256,
    string MaterializedContentSha256,
    int ExitCode,
    string ValidationLog,
    ImmutableArray<CriterionEvidence> Criteria);

public sealed record CandidateValidationRecord(
    IndependentQaEvidence Evidence,
    CandidateValidationReport Report);