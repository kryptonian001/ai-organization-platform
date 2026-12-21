using Microsoft.Extensions.Logging.Abstractions;
using Organization.Application.Runtime;
using Organization.Application.Services.Runtime;
using Organization.Contracts.Runtime;
using Organization.Domain.Executions;
using Organization.Infrastructure.Runtime;
using Xunit;

namespace AgentEvaluationTests.Runtime;

public sealed class ExecutionLifecycleRunnerTests
{
    [Fact]
    public async Task NullSeedPreventsAdmissionAndOperation()
    {
        var store = new InMemoryExecutionLifecycleStore(TimeProvider.System);
        var runner = new ExecutionLifecycleRunner(store, NullLogger<ExecutionLifecycleRunner>.Instance);
        var executionId = Guid.NewGuid();
        var invoked = false;

        await Assert.ThrowsAsync<ArgumentNullException>(() => runner.RunAsync(
            executionId,
            AdvisoryExecutionPurpose.IncidentInvestigation,
            null,
            null!,
            () =>
            {
                invoked = true;
                return Task.FromResult("Unexpected");
            },
            _ => ExecutionLifecycleStatus.Completed,
            TestContext.Current.CancellationToken));

        Assert.False(invoked);
        Assert.Null(store.Get(executionId));
        Assert.Null(store.GetWorkItem(executionId));
        Assert.Empty(store.GetAll());
        store.Start(executionId, AdvisoryExecutionPurpose.IncidentInvestigation,
            new WorkItemSeed("synthetic-organization", "Investigate incident"));
        Assert.NotNull(store.GetWorkItem(executionId));
    }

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
                new WorkItemSeed("synthetic-organization", "Investigate incident"),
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
                new WorkItemSeed("synthetic-organization", "Investigate incident"),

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
            new WorkItemSeed("synthetic-organization", "Investigate incident"),
            () => Task.FromResult("Review required"),
            _ => ExecutionLifecycleStatus.AwaitingHuman,
            TestContext.Current.CancellationToken);

        Assert.Equal("Review required", result);

        Assert.Equal(
            ExecutionLifecycleStatus.AwaitingHuman,
            store.Get(executionId)!.State.Status);
    }
}