namespace Organization.Contracts.Models.Delegation;

public sealed record DelegationResult(
    Guid ExecutionId,
    DelegationPlan Plan,
    AssignmentResult[] Results,
    string ExecutiveAssessment,
    string Status,
    DateTimeOffset StartedAt,
    DateTimeOffset CompletedAt
);