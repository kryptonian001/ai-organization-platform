using Microsoft.Extensions.Logging;
using Organization.Application.Interfaces.Runtime;
using Organization.Contracts.Runtime;
using Organization.Domain.Executions;
using Organization.Application.Runtime;

namespace Organization.Application.Services.Runtime;

public sealed class ExecutionLifecycleRunner(
    IExecutionLifecycleStore store,
    ILogger<ExecutionLifecycleRunner> logger)
{
    public async Task<T> RunAsync<T>(
        Guid executionId,
        AdvisoryExecutionPurpose purpose,
        AdvisoryExecutionOrigin? origin,
        WorkItemSeed workItem,
        Func<Task<T>> operation,
        Func<T, ExecutionLifecycleStatus> classifyOutcome,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workItem);
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(classifyOutcome);

        // Admission must occur before employee execution.
        store.Start(executionId, purpose, workItem, origin);

        T result;
        ExecutionLifecycleStatus outcome;
        ExecutionLifecycleReason reason;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            result = await operation();

            cancellationToken.ThrowIfCancellationRequested();

            outcome = classifyOutcome(result);

            reason = outcome switch
            {
                ExecutionLifecycleStatus.Completed =>
                    ExecutionLifecycleReason.AdvisoryCompleted,

                ExecutionLifecycleStatus.Failed =>
                    ExecutionLifecycleReason.UnsuccessfulResult,

                ExecutionLifecycleStatus.AwaitingHuman =>
                    ExecutionLifecycleReason.HumanReviewRequired,

                _ => throw new InvalidOperationException(
                    "Invalid execution outcome.")
            };
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            RecordExceptionalOutcome(
                executionId,
                ExecutionLifecycleStatus.Cancelled,
                ExecutionLifecycleReason.Cancellation);

            throw;
        }
        catch
        {
            RecordExceptionalOutcome(
                executionId,
                ExecutionLifecycleStatus.Failed,
                ExecutionLifecycleReason.ExecutionException);

            throw;
        }

        store.Transition(
            executionId,
            outcome,
            reason);

        return result;
    }

    private void RecordExceptionalOutcome(
        Guid executionId,
        ExecutionLifecycleStatus status,
        ExecutionLifecycleReason reason)
    {
        try
        {
            store.Transition(
                executionId,
                status,
                reason);
        }
        catch
        {
            // Preserve the original execution exception.
            // Do not grant another execution slot as a fallback.
            logger.LogError(
                "Unable to record exceptional lifecycle outcome " +
                "for execution {ExecutionId}.",
                executionId);
        }
    }
}