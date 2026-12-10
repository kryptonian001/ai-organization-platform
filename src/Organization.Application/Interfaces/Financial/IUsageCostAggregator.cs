using Organization.Contracts.Financial;

namespace Organization.Application.Interfaces.Financial;

public interface IUsageCostAggregator
{
    UsageCostSummary Aggregate(
        Guid executionId,
        IEnumerable<UsageCostRecord> costs);
}