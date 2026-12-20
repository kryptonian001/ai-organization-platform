namespace Organization.Domain.Executions;

public enum ExecutionLifecycleReason
{
    Started = 1,

    AdvisoryCompleted = 2,

    UnsuccessfulResult = 3,

    ExecutionException = 4,

    Cancellation = 5,

    HumanReviewRequired = 6
}