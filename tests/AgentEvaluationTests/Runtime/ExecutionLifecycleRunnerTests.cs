using Microsoft.Extensions.Logging.Abstractions;
using Organization.Application.Services.Runtime;
using Organization.Contracts.Runtime;
using Organization.Domain.Executions;
using Organization.Infrastructure.Runtime;
using Xunit;

namespace AgentEvaluationTests.Runtime;

public sealed class ExecutionLifecycleRunnerTests
{
    [Fact]
    public async Task ExecutionExceptionIsRetainedAndPropagated()
    {
        var store =
            new InMemoryExecutionLifecycleStore(
                TimeProvider.System);

        var runner = new ExecutionLifecycleRunner(
            store,
            NullLogger<ExecutionLifecycleRunner>.Instance);

        var executionId = Guid.NewGuid();

        var original =
            new InvalidOperationException(
                "Synthetic execution failure.");

        var observed = await Assert.ThrowsAsync<
            InvalidOperationException>(() =>
            runner.RunAsync(
                executionId,
                AdvisoryExecutionPurpose.Delegation,
                null,
                () => Task.FromException<string>(original),
                _ => ExecutionLifecycleStatus.Completed,
                TestContext.Current.CancellationToken));

        Assert.Same(original, observed);

        var record = store.Get(executionId);

        Assert.NotNull(record);

        Assert.Equal(
            ExecutionLifecycleStatus.Failed,
            record.State.Status);

        Assert.Equal(
            ExecutionLifecycleReason.ExecutionException,
            record.State.Reason);
    }

    [Fact]
    public async Task PreCancelledExecutionDoesNotInvokeOperation()
    {
        var store =
            new InMemoryExecutionLifecycleStore(
                TimeProvider.System);

        var runner = new ExecutionLifecycleRunner(
            store,
            NullLogger<ExecutionLifecycleRunner>.Instance);

        using var source =
            new CancellationTokenSource();

        source.Cancel();

        var executionId = Guid.NewGuid();

        var invocations = 0;

        await Assert.ThrowsAnyAsync<
            OperationCanceledException>(() =>
            runner.RunAsync(
                executionId,
                AdvisoryExecutionPurpose.Delegation,
                null,

                () =>
                {
                    invocations++;

                    return Task.FromResult("Unexpected");
                },

                _ => ExecutionLifecycleStatus.Completed,

                source.Token));

        Assert.Equal(0, invocations);

        Assert.Equal(
            ExecutionLifecycleStatus.Cancelled,
            store.Get(executionId)!.State.Status);
    }

    [Fact]
    public async Task TrustedOutcomeCanPauseForHumanReview()
    {
        var store =
            new InMemoryExecutionLifecycleStore(
                TimeProvider.System);

        var runner = new ExecutionLifecycleRunner(
            store,
            NullLogger<ExecutionLifecycleRunner>.Instance);

        var executionId = Guid.NewGuid();

        var result = await runner.RunAsync(
            executionId,
            AdvisoryExecutionPurpose.Delegation,
            null,
            () => Task.FromResult("Review required"),
            _ => ExecutionLifecycleStatus.AwaitingHuman,
            TestContext.Current.CancellationToken);

        Assert.Equal("Review required", result);

        Assert.Equal(
            ExecutionLifecycleStatus.AwaitingHuman,
            store.Get(executionId)!.State.Status);
    }
}