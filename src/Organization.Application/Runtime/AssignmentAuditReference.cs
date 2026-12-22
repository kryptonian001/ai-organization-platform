using Organization.Domain.WorkItems;

namespace Organization.Application.Runtime;

public sealed record AssignmentAuditReference(
    Guid AssignmentId,
    int Sequence,
    string AssignedByEmployeeId,
    string EmployeeId,
    WorkAssignmentStatus Status);