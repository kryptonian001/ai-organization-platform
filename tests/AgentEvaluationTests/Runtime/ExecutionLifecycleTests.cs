using Organization.Application.Exceptions;
using Organization.Application.Runtime;
using Organization.Contracts.Runtime;
using Organization.Domain.Executions;
using Organization.Infrastructure.Runtime;
using Xunit;

namespace AgentEvaluationTests.Runtime;

public sealed class ExecutionLifecycleTests
{
    private static WorkItemSeed Seed() => new("synthetic-organization", "Investigate incident");

    [Theory]
    [InlineData(
        ExecutionLifecycleStatus.Completed,
        ExecutionLifecycleReason.AdvisoryCompleted)]
    [InlineData(
        ExecutionLifecycleStatus.Failed,
        ExecutionLifecycleReason.ExecutionException)]
    [InlineData(
        ExecutionLifecycleStatus.Cancelled,
        ExecutionLifecycleReason.Cancellation)]
    public void TerminalExecutionReleasesActiveSlot(
        ExecutionLifecycleStatus status,
        ExecutionLifecycleReason reason)
    {
        var store =
            new InMemoryExecutionLifecycleStore(
                TimeProvider.System);

        var firstId = Guid.NewGuid();

        store.Start(
            firstId,
            AdvisoryExecutionPurpose.Delegation,
            Seed());
        store.RecordPlan(firstId, []);

        var completed = store.Transition(
            firstId,
            status,
            reason);

        Assert.Equal(
            status,
            completed.State.Status);

        Assert.True(completed.State.IsTerminal);

        Assert.NotNull(
            completed.State.CompletedAtUtc);

        Assert.Equal(
            2,
            store.GetHistory(firstId).Count);

        var second = store.Start(
            Guid.NewGuid(),
            AdvisoryExecutionPurpose.IncidentInvestigation,
            Seed());

        Assert.Equal(
            ExecutionLifecycleStatus.Running,
            second.State.Status);
    }

    [Fact]
    public void ActiveExecutionRejectsCompetingStart()
    {
        var store =
            new InMemoryExecutionLifecycleStore(
                TimeProvider.System);

        var firstId = Guid.NewGuid();

        store.Start(
            firstId,
            AdvisoryExecutionPurpose.Delegation,
            Seed());

        var secondId = Guid.NewGuid();

        Assert.Throws<ExecutionBusyException>(() =>
            store.Start(
                secondId,
                AdvisoryExecutionPurpose.IncidentInvestigation,
                Seed()));

        Assert.Null(store.Get(secondId));

        Assert.Equal(
            ExecutionLifecycleStatus.Running,
            store.Get(firstId)!.State.Status);
    }

    [Fact]
    public void AwaitingHumanRetainsSlotAndCannotResume()
    {
        var store =
            new InMemoryExecutionLifecycleStore(
                TimeProvider.System);

        var executionId = Guid.NewGuid();

        store.Start(
            executionId,
            AdvisoryExecutionPurpose.Delegation,
            Seed());

        var waiting = store.Transition(
            executionId,
            ExecutionLifecycleStatus.AwaitingHuman,
            ExecutionLifecycleReason.HumanReviewRequired);

        Assert.False(waiting.State.IsTerminal);

        Assert.Null(waiting.State.CompletedAtUtc);

        Assert.Throws<ExecutionBusyException>(() =>
            store.Start(
                Guid.NewGuid(),
                AdvisoryExecutionPurpose.IncidentInvestigation,
                Seed()));

        Assert.Throws<InvalidOperationException>(() =>
            store.Transition(
                executionId,
                ExecutionLifecycleStatus.Running,
                ExecutionLifecycleReason.Started));

        Assert.Throws<InvalidOperationException>(() =>
            store.Transition(
                executionId,
                ExecutionLifecycleStatus.Completed,
                ExecutionLifecycleReason.AdvisoryCompleted));

        store.Transition(
            executionId,
            ExecutionLifecycleStatus.Cancelled,
            ExecutionLifecycleReason.Cancellation);

        var history = store.GetHistory(executionId);

        Assert.Equal(
            new[]
            {
                ExecutionLifecycleStatus.Running,
                ExecutionLifecycleStatus.AwaitingHuman,
                ExecutionLifecycleStatus.Cancelled
            },
            history.Select(record =>
                record.State.Status));

        store.Start(
            Guid.NewGuid(),
            AdvisoryExecutionPurpose.Delegation,
            Seed());
    }

    [Fact]
    public void TerminalStateCannotBeRewritten()
    {
        var store =
            new InMemoryExecutionLifecycleStore(
                TimeProvider.System);

        var executionId = Guid.NewGuid();

        store.Start(
            executionId,
            AdvisoryExecutionPurpose.Delegation,
            Seed());
        store.RecordPlan(executionId, []);

        store.Transition(
            executionId,
            ExecutionLifecycleStatus.Completed,
            ExecutionLifecycleReason.AdvisoryCompleted);

        Assert.Throws<InvalidOperationException>(() =>
            store.Transition(
                executionId,
                ExecutionLifecycleStatus.Failed,
                ExecutionLifecycleReason.ExecutionException));

        Assert.Throws<InvalidOperationException>(() =>
            store.Start(
                executionId,
                AdvisoryExecutionPurpose.Delegation,
                Seed()));

        Assert.Equal(
            ExecutionLifecycleStatus.Completed,
            store.Get(executionId)!.State.Status);

        Assert.Equal(
            2,
            store.GetHistory(executionId).Count);
    }

    [Fact]
    public void InvalidReasonCannotChangeState()
    {
        var store =
            new InMemoryExecutionLifecycleStore(
                TimeProvider.System);

        var executionId = Guid.NewGuid();

        store.Start(
            executionId,
            AdvisoryExecutionPurpose.Delegation,
            Seed());

        Assert.Throws<ArgumentException>(() =>
            store.Transition(
                executionId,
                ExecutionLifecycleStatus.Completed,
                ExecutionLifecycleReason.Cancellation));

        Assert.Equal(
            ExecutionLifecycleStatus.Running,
            store.Get(executionId)!.State.Status);

        Assert.Single(
            store.GetHistory(executionId));
    }

    [Fact]
    public async Task ConcurrentAdmissionAllowsOnlyOneExecution()
    {
        var ct = TestContext.Current.CancellationToken;

        var store =
            new InMemoryExecutionLifecycleStore(
                TimeProvider.System);

        var startSignal =
            new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<bool> AttemptStart()
        {
            await startSignal.Task.WaitAsync(ct);

            try
            {
                store.Start(
                    Guid.NewGuid(),
                    AdvisoryExecutionPurpose.Delegation,
                    Seed());

                return true;
            }
            catch (ExecutionBusyException)
            {
                return false;
            }
        }

        var attempts = Enumerable.Range(0, 8)
            .Select(_ => AttemptStart())
            .ToArray();

        startSignal.TrySetResult(true);

        var outcomes = await Task.WhenAll(attempts);

        Assert.Single(
            outcomes,
            accepted => accepted);

        Assert.Single(store.GetAll());
    }
}