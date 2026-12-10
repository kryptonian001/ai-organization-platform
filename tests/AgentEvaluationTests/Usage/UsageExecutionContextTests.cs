using Agents.Runtime.Context;
using Xunit;

namespace AgentEvaluationTests.Usage;

public sealed class UsageExecutionContextTests
{
    [Fact]
    public void USG_013_RestoresNestedScope()
    {
        var context = new UsageExecutionContext();

        var executionId = Guid.NewGuid();
        var assignmentId = Guid.NewGuid();

        Assert.Null(context.Current);

        using (context.BeginScope(executionId))
        {
            Assert.Equal(
                executionId,
                context.Current!.ExecutionId);

            Assert.Null(context.Current.AssignmentId);

            using (context.BeginScope(
                executionId,
                assignmentId))
            {
                Assert.Equal(
                    assignmentId,
                    context.Current!.AssignmentId);
            }

            Assert.Equal(
                executionId,
                context.Current!.ExecutionId);

            Assert.Null(context.Current.AssignmentId);
        }

        Assert.Null(context.Current);
    }

    [Fact]
    public async Task USG_014_ContextFlowsAcrossAwait()
    {
        var context = new UsageExecutionContext();
        var executionId = Guid.NewGuid();

        using (context.BeginScope(executionId))
        {
            await Task.Yield();

            Assert.Equal(
                executionId,
                context.Current!.ExecutionId);
        }

        Assert.Null(context.Current);
    }

    [Fact]
    public async Task USG_015_ConcurrentContextsRemainSeparate()
    {
        var context = new UsageExecutionContext();

        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();

        var firstReady = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var secondReady = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<Guid> ExecuteAsync(
            Guid id,
            TaskCompletionSource<bool> ready,
            Task otherReady)
        {
            using var scope = context.BeginScope(id);

            ready.TrySetResult(true);

            await otherReady.WaitAsync(
                TimeSpan.FromSeconds(5));

            return context.Current!.ExecutionId;
        }

        var results = await Task.WhenAll(
            ExecuteAsync(
                firstId,
                firstReady,
                secondReady.Task),
            ExecuteAsync(
                secondId,
                secondReady,
                firstReady.Task));

        Assert.Equal(firstId, results[0]);
        Assert.Equal(secondId, results[1]);
        Assert.Null(context.Current);
    }
}