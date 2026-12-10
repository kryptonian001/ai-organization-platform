using AgentEvaluationTests.Infrastructure;
using Organization.Contracts.Models.Delegation;
using System.Text.Json;
using Xunit;

namespace AgentEvaluationTests.Delegation;

public sealed class DelegationIsolationTests
{
    [Fact]
    public async Task DEL_REL_008_Executions_RemainIndependent()
    {
        await using var fixture = new AgentTestFixture();

        const string firstMarker = "DEL-X729-PHOENIX";
        const string secondMarker = "DEL-NEW-441";

        var plan = DelegationTestData.CreatePlan(
            DelegationTestData.CreateAssignment(1, "SRE"));

        var ctoCalls = 0;

        fixture.RegisterAgent(
            "CTO",
            (_, _, _) =>
            {
                var count = Interlocked.Increment(
                    ref ctoCalls);

                var response = count % 2 == 1
                    ? JsonSerializer.Serialize(plan)
                    : "Executive assessment completed.";

                return Task.FromResult(
                    MockChatClientFactory.CreateResponse(
                        response));
            });

        fixture.RegisterTextAgent(
            "SRE",
            "Investigation completed.");

        var service = fixture.Build();

        var firstResult = await service.ExecuteAsync(
            new DelegationRequest(
                $"Investigate incident {firstMarker}."));

        var secondResult = await service.ExecuteAsync(
            new DelegationRequest(
                $"Investigate incident {secondMarker}."));

        Assert.NotEqual(
            firstResult.ExecutionId,
            secondResult.ExecutionId);

        Assert.NotEqual(
            firstResult.Results[0].AssignmentId,
            secondResult.Results[0].AssignmentId);

        var sreInvocations =
            fixture.Tracker.GetInvocations("SRE");

        Assert.Equal(2, sreInvocations.Count);

        Assert.Contains(
            sreInvocations[0].Messages,
            message => message.Contains(firstMarker));

        Assert.Contains(
            sreInvocations[1].Messages,
            message => message.Contains(secondMarker));

        Assert.DoesNotContain(
            sreInvocations[1].Messages,
            message => message.Contains(firstMarker));

        var ctoInvocations =
            fixture.Tracker.GetInvocations("CTO");

        Assert.Equal(4, ctoInvocations.Count);

        foreach (var invocation in ctoInvocations.Skip(2))
        {
            Assert.DoesNotContain(
                invocation.Messages,
                message => message.Contains(firstMarker));
        }

        Assert.Equal("Completed", firstResult.Status);
        Assert.Equal("Completed", secondResult.Status);
    }
}