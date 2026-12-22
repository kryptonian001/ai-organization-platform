using System.Collections.Immutable;
using Organization.Contracts.Runtime;
using Organization.Domain.Executions;
using Organization.Domain.WorkItems;

namespace Organization.Application.Runtime;

public sealed record ExecutionAuditEntry(
    long Sequence,
    DateTimeOffset OccurredAtUtc,
    ExecutionAuditKind Kind,
    Guid ExecutionId,
    Guid WorkItemId,
    string OrganizationId,
    AdvisoryExecutionPurpose Purpose,
    string? InitiatingPrincipal,
    ExecutionLifecycleStatus LifecycleStatus,
    ExecutionLifecycleReason LifecycleReason,
    Guid? ChangedAssignmentId,
    bool PlanRecorded,
    bool IsAccepted,
    ImmutableArray<AssignmentAuditReference> Assignments,
    ImmutableArray<EscalationRecord> Escalations);