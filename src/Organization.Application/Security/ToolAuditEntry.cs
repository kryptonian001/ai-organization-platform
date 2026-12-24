namespace Organization.Application.Security;

public enum ToolAuditOutcome
{
    Denied = 1,
    Authorized,
    Completed,
    Failed,
    Cancelled
}

public sealed record ToolAuditEntry(
    Guid InvocationId,
    DateTimeOffset OccurredAtUtc,
    string? OrganizationId,
    string? EmployeeId,
    string? AgentKey,
    Guid? ExecutionId,
    Guid? AssignmentId,
    string ToolName,
    string? ResourceId,
    ToolAuditOutcome Outcome,
    string Reason,
    string PolicyVersion);