using Organization.Contracts.Financial;

namespace Organization.Application.Interfaces.Usage;

public enum FinancialRecordDisposition
{
    Added = 1,
    IdenticalDuplicate = 2,
    ConflictingDuplicate = 3
}

public interface IFinancialUsageRecorder
{
    FinancialRecordDisposition RecordFinancial(UsageCostRecord record);

    IReadOnlyList<UsageCostRecord> GetFinancialRecords();

    IReadOnlyList<UsageCostRecord> GetFinancialRecords(Guid executionId);

    (IReadOnlyList<UsageCostRecord> Records, IReadOnlySet<Guid> ConflictingRequestIds) GetFinancialSnapshot();
}
