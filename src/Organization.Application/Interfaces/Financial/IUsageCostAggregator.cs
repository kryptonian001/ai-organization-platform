using Organization.Contracts.Financial;
using Organization.Contracts.Usage;

namespace Organization.Application.Interfaces.Financial;

public interface IUsageCostAggregator
{
    UsageCostSummary Aggregate(
        Guid executionId,
        IEnumerable<UsageCostRecord> costs);

    UsageCostAggregate Aggregate(
        UsageCostAggregationQuery query,
        IEnumerable<UsageCostRecord> costs);

    UsageCostAggregate Aggregate(
        UsageCostAggregationQuery query,
        IEnumerable<TokenUsageRecord> usage,
        IEnumerable<UsageCostRecord> costs);

    UsageCostAggregate Aggregate(
        UsageCostAggregationQuery query,
        IEnumerable<TokenUsageRecord> usage,
        IEnumerable<UsageCostRecord> costs,
        IReadOnlySet<Guid> conflictingRequestIds);
}
