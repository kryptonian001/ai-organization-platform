using System.Collections.Concurrent;
using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;

namespace Organization.Infrastructure.Usage;

public sealed class InMemoryUsageRecorder
    : IUsageRecorder, IFinancialUsageRecorder
{
    private readonly ConcurrentQueue<TokenUsageRecord> _records = new();
    private readonly ConcurrentDictionary<Guid, UsageCostRecord> _financialRecords = new();

    public void Record(TokenUsageRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        _records.Enqueue(record);
    }

    public IReadOnlyList<TokenUsageRecord> GetRecords()
    {
        return _records.ToArray();
    }

    public IReadOnlyList<TokenUsageRecord> GetRecords(Guid executionId)
    {
        return _records.Where(x => x.ExecutionId == executionId).ToArray();
    }

    public FinancialRecordDisposition RecordFinancial(UsageCostRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (record.RequestId == Guid.Empty)
        {
            throw new ArgumentException("A financial request identity is required.", nameof(record));
        }

        if (_financialRecords.TryAdd(record.RequestId, record))
        {
            return FinancialRecordDisposition.Added;
        }

        var existing = _financialRecords[record.RequestId];
        return AreEquivalent(existing, record)
            ? FinancialRecordDisposition.IdenticalDuplicate
            : FinancialRecordDisposition.ConflictingDuplicate;
    }

    public IReadOnlyList<UsageCostRecord> GetFinancialRecords()
    {
        return _financialRecords.Values.OrderBy(x => x.RequestId).ToArray();
    }

    public IReadOnlyList<UsageCostRecord> GetFinancialRecords(Guid executionId)
    {
        return _financialRecords.Values
            .Where(x => x.ExecutionId == executionId)
            .OrderBy(x => x.RequestId)
            .ToArray();
    }

    private static bool AreEquivalent(UsageCostRecord left, UsageCostRecord right)
    {
        if (left with { CalculatedAt = default } != right with { CalculatedAt = default } ||
            left.CacheWriteRetentionTokens.Count != right.CacheWriteRetentionTokens.Count)
        {
            return false;
        }

        return left.CacheWriteRetentionTokens.All(pair =>
            right.CacheWriteRetentionTokens.TryGetValue(pair.Key, out var value) &&
            pair.Value == value);
    }
}
