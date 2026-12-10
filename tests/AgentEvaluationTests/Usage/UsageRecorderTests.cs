using Organization.Contracts.Usage;
using Organization.Infrastructure.Usage;
using Xunit;

namespace AgentEvaluationTests.Usage;

public sealed class UsageRecorderTests
{
    private static TokenUsageRecord CreateRecord(
        Guid executionId)
    {
        var now = DateTimeOffset.UtcNow;

        return new TokenUsageRecord(
            Guid.NewGuid(),
            executionId,
            null,
            "CTO",
            "Mock",
            "test-model",
            "test-model",
            100,
            50,
            150,
            null,
            now,
            now,
            TimeSpan.Zero,
            UsageExecutionStatus.Completed,
            null,
            false);
    }

    [Fact]
    public void USG_016_FiltersByExecutionId()
    {
        var recorder = new InMemoryUsageRecorder();

        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();

        recorder.Record(CreateRecord(firstId));
        recorder.Record(CreateRecord(firstId));
        recorder.Record(CreateRecord(secondId));

        Assert.Equal(
            3,
            recorder.GetRecords().Count);

        Assert.Equal(
            2,
            recorder.GetRecords(firstId).Count);

        Assert.Single(
            recorder.GetRecords(secondId));

        Assert.Empty(
            recorder.GetRecords(Guid.NewGuid()));
    }

    [Fact]
    public void USG_017_ConcurrentRecordingPreservesRecords()
    {
        var recorder = new InMemoryUsageRecorder();
        var executionId = Guid.NewGuid();

        Parallel.For(
            0,
            1000,
            _ => recorder.Record(
                CreateRecord(executionId)));

        var records = recorder.GetRecords(executionId);

        Assert.Equal(1000, records.Count);

        Assert.Equal(
            1000,
            records
                .Select(x => x.RequestId)
                .Distinct()
                .Count());
    }
}