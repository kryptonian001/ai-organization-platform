using Organization.Application.Security;
using Organization.Domain.Security;
using System;
using System.Collections.Generic;
using System.Text;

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
    string PolicyVersion)
{
    public HumanApproval? Approval { get; init; }
}
