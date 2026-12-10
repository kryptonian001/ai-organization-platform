using System.Collections.Concurrent;
using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Usage;

namespace Organization.Infrastructure.Usage;

public sealed class InMemoryUsageRecorder
    : IUsageRecorder
{
    private readonly ConcurrentQueue<TokenUsageRecord>
        _records = new();

    public void Record(TokenUsageRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        _records.Enqueue(record);
    }

    public IReadOnlyList<TokenUsageRecord> GetRecords()
    {
        return _records.ToArray();
    }

    public IReadOnlyList<TokenUsageRecord> GetRecords(
        Guid executionId)
    {
        return _records
            .Where(x => x.ExecutionId == executionId)
            .ToArray();
    }
}