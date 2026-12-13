using System.Collections.Concurrent;
using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;

namespace Organization.Infrastructure.Usage;

public sealed class InMemoryUsageRecorder
    : IUsageRecorder, IFinancialUsageRecorder
{
    private readonly ConcurrentQueue<TokenUsageRecord> _records = new();
    private readonly object _financialSync = new();
    private readonly Dictionary<Guid, UsageCostRecord> _financialRecords = [];
    private readonly HashSet<Guid> _financialConflicts = [];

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

        lock (_financialSync)
        {
            if (!_financialRecords.TryGetValue(record.RequestId, out var existing))
            {
                _financialRecords.Add(record.RequestId, record);
                return FinancialRecordDisposition.Added;
            }

            if (existing.IsFinanciallyEquivalentTo(record))
            {
                return FinancialRecordDisposition.IdenticalDuplicate;
            }

            _financialConflicts.Add(record.RequestId);
            return FinancialRecordDisposition.ConflictingDuplicate;
        }
    }

    public IReadOnlyList<UsageCostRecord> GetFinancialRecords()
    {
        lock (_financialSync)
        {
            return _financialRecords.Values.OrderBy(record => record.RequestId).ToArray();
        }
    }

    public IReadOnlyList<UsageCostRecord> GetFinancialRecords(Guid executionId)
    {
        lock (_financialSync)
        {
            return _financialRecords.Values
                .Where(record => record.ExecutionId == executionId)
                .OrderBy(record => record.RequestId)
                .ToArray();
        }
    }

    public (IReadOnlyList<UsageCostRecord> Records, IReadOnlySet<Guid> ConflictingRequestIds)
        GetFinancialSnapshot()
    {
        lock (_financialSync)
        {
            return (
                _financialRecords.Values.OrderBy(record => record.RequestId).ToArray(),
                new HashSet<Guid>(_financialConflicts));
        }
    }
}
