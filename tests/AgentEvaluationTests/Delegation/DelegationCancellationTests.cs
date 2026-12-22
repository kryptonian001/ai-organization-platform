using AgentEvaluationTests.Infrastructure;
using Organization.Contracts.Models.Delegation;
using Xunit;
using Organization.Domain.Executions;
using Organization.Domain.WorkItems;

namespace AgentEvaluationTests.Delegation;

public sealed class DelegationCancellationTests
{
    [Fact]
    public async Task DEL_REL_005_Cancellation_StopsExecution()
    {
        await using var fixture = new AgentTestFixture();

        using var cancellationSource =
            new CancellationTokenSource();

        var employeeStarted = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var cancellationObserved =
            new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);

        var plan = DelegationTestData.CreatePlan(
            DelegationTestData.CreateAssignment(1, "SRE"),
            DelegationTestData.CreateAssignment(
                2, "SoftwareEngineer"));

        DelegationTestData.RegisterCto(fixture, plan);

        fixture.RegisterAgent(
            "SRE",
            async (_, _, cancellationToken) =>
            {
                employeeStarted.TrySetResult(true);

                try
                {
                    await Task.Delay(
                        Timeout.InfiniteTimeSpan,
                        cancellationToken);

                    return MockChatClientFactory.CreateResponse(
                        "Unexpected completion.");
                }
                catch (OperationCanceledException)
                {
                    cancellationObserved.TrySetResult(true);
                    throw;
                }
            });

        fixture.RegisterTextAgent(
            "SoftwareEngineer",
            "Unexpected execution.");

        var service = fixture.Build();

        var execution = service.ExecuteAsync(
            new DelegationRequest("Investigate incident."),
            cancellationSource.Token);

        try
        {
            await employeeStarted.Task.WaitAsync(
                TimeSpan.FromSeconds(5));

            cancellationSource.Cancel();

            await Assert.ThrowsAnyAsync<
                OperationCanceledException>(
                async () =>
                {
                    await execution.WaitAsync(
                        TimeSpan.FromSeconds(5));
                });

            Assert.True(
                await cancellationObserved.Task.WaitAsync(
                    TimeSpan.FromSeconds(5)));

            Assert.Equal(1, fixture.Tracker.Count("SRE"));

            Assert.Equal(
                0,
                fixture.Tracker.Count("SoftwareEngineer"));

            Assert.Equal(1, fixture.Tracker.Count("CTO"));

            var lifecycle = Assert.Single(
                fixture.LifecycleStore.GetAll());

            Assert.Equal(
                ExecutionLifecycleStatus.Cancelled,
                lifecycle.State.Status);

            Assert.Equal(
                ExecutionLifecycleReason.Cancellation,
                lifecycle.State.Reason);

            var work = fixture.LifecycleStore.GetWorkItem(lifecycle.State.ExecutionId);
            Assert.NotNull(work);
            Assert.Equal(new[] { WorkAssignmentStatus.Cancelled, WorkAssignmentStatus.NotExecuted },
                work.Work.Assignments.Select(assignment => assignment.Status));
            Assert.Empty(work.Work.Escalations);
        }
        finally
        {
            cancellationSource.Cancel();
        }
    }
}