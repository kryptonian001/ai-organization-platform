namespace Organization.Contracts.Models.Delegation;

public sealed record AssignmentResult(
    Guid AssignmentId,
    int Sequence,
    string EmployeeRole,
    string Title,
    string Status,
    string Output,
    DateTimeOffset StartedAt,
    DateTimeOffset CompletedAt
);