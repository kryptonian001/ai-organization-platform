namespace Organization.Domain.Executions;

public sealed class ExecutionLifecycle
{
    private ExecutionLifecycle(
        Guid executionId,
        ExecutionLifecycleStatus status,
        ExecutionLifecycleReason reason,
        DateTimeOffset startedAtUtc,
        DateTimeOffset changedAtUtc)
    {
        ExecutionId = executionId;
        Status = status;
        Reason = reason;
        StartedAtUtc = startedAtUtc;
        ChangedAtUtc = changedAtUtc;
    }

    public Guid ExecutionId { get; }

    public ExecutionLifecycleStatus Status { get; }

    public ExecutionLifecycleReason Reason { get; }

    public DateTimeOffset StartedAtUtc { get; }

    public DateTimeOffset ChangedAtUtc { get; }

    public bool IsTerminal =>
        Status is
            ExecutionLifecycleStatus.Completed or
            ExecutionLifecycleStatus.Failed or
            ExecutionLifecycleStatus.Cancelled;

    public DateTimeOffset? CompletedAtUtc =>
        IsTerminal ? ChangedAtUtc : null;

    public static ExecutionLifecycle Start(
        Guid executionId,
        DateTimeOffset now)
    {
        if (executionId == Guid.Empty)
        {
            throw new ArgumentException(
                "Execution ID is required.",
                nameof(executionId));
        }

        var utc = now.ToUniversalTime();

        return new ExecutionLifecycle(
            executionId,
            ExecutionLifecycleStatus.Running,
            ExecutionLifecycleReason.Started,
            utc,
            utc);
    }

    public ExecutionLifecycle Transition(
        ExecutionLifecycleStatus next,
        ExecutionLifecycleReason reason,
        DateTimeOffset now)
    {
        if (!CanTransitionTo(next))
        {
            throw new InvalidOperationException(
                $"Execution cannot transition from " +
                $"{Status} to {next}.");
        }

        if (!IsValidReason(next, reason))
        {
            throw new ArgumentException(
                "Reason is incompatible with the requested state.",
                nameof(reason));
        }

        var utc = now.ToUniversalTime();

        // Preserve chronological evidence even if
        // the system clock moves backward.
        var changedAt =
            utc < ChangedAtUtc
                ? ChangedAtUtc
                : utc;

        return new ExecutionLifecycle(
            ExecutionId,
            next,
            reason,
            StartedAtUtc,
            changedAt);
    }

    private bool CanTransitionTo(
        ExecutionLifecycleStatus next)
    {
        return Status switch
        {
            ExecutionLifecycleStatus.Running =>
                next is
                    ExecutionLifecycleStatus.Completed or
                    ExecutionLifecycleStatus.Failed or
                    ExecutionLifecycleStatus.Cancelled or
                    ExecutionLifecycleStatus.AwaitingHuman,

            ExecutionLifecycleStatus.AwaitingHuman =>
                next == ExecutionLifecycleStatus.Cancelled,

            _ => false
        };
    }

    private static bool IsValidReason(
        ExecutionLifecycleStatus next,
        ExecutionLifecycleReason reason)
    {
        return next switch
        {
            ExecutionLifecycleStatus.Completed =>
                reason == ExecutionLifecycleReason.AdvisoryCompleted,

            ExecutionLifecycleStatus.Failed =>
                reason is
                    ExecutionLifecycleReason.UnsuccessfulResult or
                    ExecutionLifecycleReason.ExecutionException,

            ExecutionLifecycleStatus.Cancelled =>
                reason == ExecutionLifecycleReason.Cancellation,

            ExecutionLifecycleStatus.AwaitingHuman =>
                reason == ExecutionLifecycleReason.HumanReviewRequired,

            _ => false
        };
    }
}