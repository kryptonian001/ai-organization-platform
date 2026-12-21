using Organization.Domain.Employees;

namespace Organization.Domain.WorkItems;

public sealed record EscalationRecord(
    Guid? AssignmentId,
    string? RelatedEmployeeId,
    ReportingAuthorityKind TargetKind,
    string? TargetEmployeeId,
    EscalationReason Reason
);