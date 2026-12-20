namespace Organization.Domain.Executions;

public enum ExecutionLifecycleStatus
{
    Running = 1,

    AwaitingHuman = 2,

    Completed = 3,

    Failed = 4,

    Cancelled = 5
}