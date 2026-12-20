using Agents.Runtime.Context;
using Organization.Contracts.Runtime;
using Xunit;

namespace AgentEvaluationTests.Usage;

public sealed class AdvisoryExecutionContextTests
{
    private static readonly AdvisoryExecutionOrigin Origin =
        new(
            "local-human-operator",
            AdvisoryExecutionPurpose.Delegation);

    [Fact]
    public void AssignmentInheritsTrustedOrigin()
    {
        var context = new UsageExecutionContext();

        var executionId = Guid.NewGuid();
        var assignmentId = Guid.NewGuid();

        using (context.BeginAdvisoryScope(
            executionId,
            Origin))
        {
            Assert.Equal(
                Origin,
                context.GetExecutionScopeSnapshot().Origin);

            using (context.BeginScope(
                executionId,
                assignmentId))
            {
                var snapshot =
                    context.GetExecutionScopeSnapshot();

                Assert.Equal(
                    executionId,
                    snapshot.Correlation.ExecutionId);

                Assert.Equal(
                    assignmentId,
                    snapshot.Correlation.AssignmentId);

                Assert.Equal(Origin, snapshot.Origin);
            }

            var restored =
                context.GetExecutionScopeSnapshot();

            Assert.Equal(Origin, restored.Origin);

            Assert.Null(
                restored.Correlation.AssignmentId);
        }

        Assert.Null(context.Current);
    }

    [Fact]
    public void DifferentExecutionDoesNotInheritOrigin()
    {
        var context = new UsageExecutionContext();

        using (context.BeginAdvisoryScope(
            Guid.NewGuid(),
            Origin))
        {
            using (context.BeginScope(Guid.NewGuid()))
            {
                Assert.Null(
                    context.GetExecutionScopeSnapshot().Origin);
            }

            Assert.Equal(
                Origin,
                context.GetExecutionScopeSnapshot().Origin);
        }

        Assert.Null(context.Current);
    }

    [Fact]
    public void CorrelationOnlyScopeCannotManufactureOrigin()
    {
        var context = new UsageExecutionContext();

        using var scope =
            context.BeginScope(
                Guid.NewGuid(),
                Guid.NewGuid());

        Assert.Null(
            context.GetExecutionScopeSnapshot().Origin);
    }

    [Fact]
    public async Task OriginFlowsAcrossAwait()
    {
        var context = new UsageExecutionContext();

        using (context.BeginAdvisoryScope(
            Guid.NewGuid(),
            Origin))
        {
            await Task.Yield();

            Assert.Equal(
                Origin,
                context.GetExecutionScopeSnapshot().Origin);
        }

        Assert.Null(context.Current);
    }

    [Fact]
    public async Task ConcurrentOriginsRemainIsolated()
    {
        var context = new UsageExecutionContext();

        var ct = TestContext.Current.CancellationToken;

        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();

        var firstOrigin = new AdvisoryExecutionOrigin(
            "local-human-operator",
            AdvisoryExecutionPurpose.Delegation);

        var secondOrigin = new AdvisoryExecutionOrigin(
            "local-human-operator",
            AdvisoryExecutionPurpose.IncidentInvestigation);

        var firstReady = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var secondReady = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<ExecutionScopeSnapshot> ExecuteAsync(
            Guid executionId,
            AdvisoryExecutionOrigin origin,
            TaskCompletionSource<bool> ready,
            Task otherReady)
        {
            using var scope = context.BeginAdvisoryScope(
                executionId,
                origin);

            ready.TrySetResult(true);

            await otherReady.WaitAsync(
                TimeSpan.FromSeconds(5),
                ct);

            return context.GetExecutionScopeSnapshot();
        }

        var results = await Task.WhenAll(
            ExecuteAsync(
                firstId,
                firstOrigin,
                firstReady,
                secondReady.Task),

            ExecuteAsync(
                secondId,
                secondOrigin,
                secondReady,
                firstReady.Task));

        Assert.Equal(
            firstId,
            results[0].Correlation.ExecutionId);

        Assert.Equal(firstOrigin, results[0].Origin);

        Assert.Equal(
            secondId,
            results[1].Correlation.ExecutionId);

        Assert.Equal(secondOrigin, results[1].Origin);

        Assert.Null(context.Current);
    }

    [Fact]
    public void InvalidAdvisoryPurposeIsRejected()
    {
        var context = new UsageExecutionContext();

        var invalidOrigin = new AdvisoryExecutionOrigin(
            "local-human-operator",
            (AdvisoryExecutionPurpose)999);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            context.BeginAdvisoryScope(
                Guid.NewGuid(),
                invalidOrigin));

        Assert.Null(context.Current);
    }
}