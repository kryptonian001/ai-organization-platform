using Organization.Contracts.Financial;
using Organization.Contracts.Usage;

namespace Organization.Application.Interfaces.Financial;

/// <summary>
/// Aggregates process-local financial evidence. Structural validity or recorder acceptance alone
/// does not establish that an actual monetary amount was calculated from authorized pricing.
/// </summary>
public interface IUsageCostAggregator
{
    /// <summary>
    /// Aggregates a legacy execution summary without original usage evidence. Calculated and
    /// known-zero amounts cannot be included as verified actual costs; this overload does not
    /// provide durable or cross-process accounting guarantees.
    /// </summary>
    UsageCostSummary Aggregate(
        Guid executionId,
        IEnumerable<UsageCostRecord> costs);

    /// <summary>
    /// Aggregates financial records without original usage evidence. Actual monetary amounts
    /// remain unresolved; estimates are kept separately and are not provenance-verified actuals.
    /// </summary>
    UsageCostAggregate Aggregate(
        UsageCostAggregationQuery query,
        IEnumerable<UsageCostRecord> costs);

    /// <summary>
    /// Aggregates against the selected original usage population and independently recalculates
    /// actual results before including their amounts in trusted subtotals.
    /// </summary>
    UsageCostAggregate Aggregate(
        UsageCostAggregationQuery query,
        IEnumerable<TokenUsageRecord> usage,
        IEnumerable<UsageCostRecord> costs);

    /// <summary>
    /// Aggregates against original usage evidence and the recorder's process-local conflict snapshot.
    /// Conflicts are evaluated before attribution filtering can conceal them.
    /// </summary>
    UsageCostAggregate Aggregate(
        UsageCostAggregationQuery query,
        IEnumerable<TokenUsageRecord> usage,
        IEnumerable<UsageCostRecord> costs,
        IReadOnlySet<Guid> conflictingRequestIds);
}
