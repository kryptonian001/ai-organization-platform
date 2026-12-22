namespace Organization.Application.Runtime;

public enum ExecutionAuditKind
{
    ExecutionAdmitted = 1,
    LifecycleChanged = 2,
    PlanRecorded = 3,
    AssignmentStarted = 4,
    AssignmentFinished = 5
}