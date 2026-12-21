namespace Organization.Domain.WorkItems;

public enum WorkAssignmentStatus
{
    Planned = 1,
    Running,
    Completed,
    Failed,
    Cancelled,
    NotExecuted
}