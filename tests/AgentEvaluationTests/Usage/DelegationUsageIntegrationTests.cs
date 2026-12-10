using AgentEvaluationTests.Delegation;
using AgentEvaluationTests.Infrastructure;
using Microsoft.Extensions.AI;
using Organization.Contracts.Models.Delegation;
using Organization.Contracts.Usage;
using System.Text.Json;
using Xunit;

namespace AgentEvaluationTests.Usage;

public sealed class DelegationUsageIntegrationTests
{
    [Fact]
    public async Task USG_018_DelegationUsageIsCorrelated()
    {
        await using var fixture =
            new AgentTestFixture();

        var plan = DelegationTestData.CreatePlan(
            DelegationTestData.CreateAssignment(
                1,
                "SRE"));

        var ctoCalls = 0;

        fixture.RegisterAgent(
            "CTO",
            (_, _, _) =>
            {
                var call = Interlocked.Increment(
                    ref ctoCalls);

                var text = call == 1
                    ? JsonSerializer.Serialize(plan)
                    : "Executive assessment completed.";

                return Task.FromResult(
                    CreateResponse(text, 100, 50));
            });

        fixture.RegisterAgent(
            "SRE",
            (_, _, _) => Task.FromResult(
                CreateResponse(
                    "Investigation completed.",
                    200,
                    100)));

        var service = fixture.Build();

        var result = await service.ExecuteAsync(
            new DelegationRequest(
            "Investigate website failure."),
            cancellationToken: TestContext.Current.CancellationToken);

        var assignment = Assert.Single(result.Results);

        var records = fixture.UsageRecorder.GetRecords(
            result.ExecutionId);

        Assert.Equal(3, records.Count);

        var ctoRecords = records
            .Where(x => x.AgentName == "CTO")
            .ToArray();

        Assert.Equal(2, ctoRecords.Length);

        Assert.All(
            ctoRecords,
            record => Assert.Null(record.AssignmentId));

        var sreRecord = Assert.Single(
            records.Where(x => x.AgentName == "SRE"));

        Assert.Equal(
            assignment.AssignmentId,
            sreRecord.AssignmentId);

        Assert.All(
            records,
            record =>
            {
                Assert.Equal(
                    result.ExecutionId,
                    record.ExecutionId);

                Assert.Equal(
                    UsageExecutionStatus.Completed,
                    record.Status);

                Assert.True(
                    record.HasCompleteTokenCounts);
            });

        Assert.Equal(
            400L,
            records.Sum(x => x.InputTokens!.Value));

        Assert.Equal(
            200L,
            records.Sum(x => x.OutputTokens!.Value));

        Assert.Equal(
            600L,
            records.Sum(x => x.TotalTokens!.Value));

        Assert.Equal(
            fixture.Tracker.TotalCount,
            records.Count);
    }

    private static ChatResponse CreateResponse(
        string text,
        long inputTokens,
        long outputTokens)
    {
        return new ChatResponse(
            new ChatMessage(
                ChatRole.Assistant,
                text))
        {
            ModelId = "test-model",
            Usage = new UsageDetails
            {
                InputTokenCount = inputTokens,
                OutputTokenCount = outputTokens,
                TotalTokenCount =
                    inputTokens + outputTokens
            }
        };
    }
}