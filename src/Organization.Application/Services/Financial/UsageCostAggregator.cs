using Organization.Application.Interfaces.Financial;
using Organization.Contracts.Financial;

namespace Organization.Application.Services.Financial;

public sealed class UsageCostAggregator
    : IUsageCostAggregator
{
    public UsageCostSummary Aggregate(
        Guid executionId,
        IEnumerable<UsageCostRecord> costs)
    {
        ArgumentNullException.ThrowIfNull(costs);

        if (executionId == Guid.Empty)
        {
            throw new ArgumentException(
                "Execution ID is required.",
                nameof(executionId));
        }

        var records = costs.ToArray();

        foreach (var record in records)
        {
            ValidateRecord(executionId, record);
        }

        if (records
            .GroupBy(x => x.RequestId)
            .Any(group => group.Count() > 1))
        {
            throw new InvalidOperationException(
                "Duplicate usage request IDs detected.");
        }

        var calculated = records
            .Where(x =>
                x.Status == UsageCostStatus.Calculated)
            .ToArray();

        var estimated = records
            .Where(x =>
                x.Status == UsageCostStatus.Estimated)
            .ToArray();

        var numeric = records
            .Where(x => x.TotalCost.HasValue)
            .ToArray();

        var currencies = numeric
            .Select(x => x.Currency!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (currencies.Length > 1)
        {
            throw new InvalidOperationException(
                "Cannot aggregate multiple currencies.");
        }

        var unknownCount =
            records.Length - numeric.Length;

        return new UsageCostSummary(
            ExecutionId: executionId,
            RequestCount: records.Length,
            CalculatedRequestCount: calculated.Length,
            EstimatedRequestCount: estimated.Length,
            UnknownCostRequestCount: unknownCount,
            CalculatedSubtotal: SumOrNull(calculated),
            EstimatedSubtotal: SumOrNull(estimated),
            ReportedCostSubtotal: SumOrNull(numeric),
            AllRequestsPriced:
                records.Length > 0 &&
                unknownCount == 0,
            AllRequestsCalculated:
                records.Length > 0 &&
                calculated.Length == records.Length,
            Currency: currencies.Length == 1
                ? currencies[0].ToUpperInvariant()
                : null,
            Costs: Array.AsReadOnly(records));
    }

    private static decimal? SumOrNull(
        UsageCostRecord[] records)
    {
        return records.Length == 0
            ? null
            : records.Sum(x => x.TotalCost!.Value);
    }

    private static void ValidateRecord(
        Guid executionId,
        UsageCostRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (record.RequestId == Guid.Empty)
        {
            throw new InvalidOperationException(
                "Usage request ID is missing.");
        }

        if (record.ExecutionId != executionId)
        {
            throw new InvalidOperationException(
                "Usage record belongs to another execution.");
        }

        if (!Enum.IsDefined(record.Status))
        {
            throw new InvalidOperationException(
                "Unknown usage cost status.");
        }

        var shouldHaveCost =
            record.Status is UsageCostStatus.Calculated
                or UsageCostStatus.Estimated;

        if (shouldHaveCost != record.TotalCost.HasValue)
        {
            throw new InvalidOperationException(
                "Cost amount and status are inconsistent.");
        }

        if (record.TotalCost is < 0)
        {
            throw new InvalidOperationException(
                "Negative usage costs are unsupported.");
        }

        if (record.TotalCost.HasValue &&
            string.IsNullOrWhiteSpace(record.Currency))
        {
            throw new InvalidOperationException(
                "A numeric cost requires a currency.");
        }
    }
}