using Organization.Contracts.Usage;

namespace Organization.Application.Runtime;

public sealed record UsageAuditReference(
    Guid RequestId,
    Guid ExecutionId,
    Guid? AssignmentId,
    string EmployeeIdentity,
    DateTimeOffset StartedAt,
    DateTimeOffset CompletedAt,
    UsageExecutionStatus Status,
    UsageCorrelationStatus CorrelationStatus);