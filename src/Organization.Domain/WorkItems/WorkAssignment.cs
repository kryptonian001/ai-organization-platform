using System.Collections.Immutable;

namespace Organization.Domain.WorkItems;

public sealed record WorkAssignment(
    Guid AssignmentId,
    int Sequence,
    string AssignedByEmployeeId,
    string EmployeeId,
    string AgentKey,
    string Title,
    string Objective,
    ImmutableArray<string> AcceptanceCriteria,
    ImmutableArray<string> Constraints,
    WorkAssignmentStatus Status
);