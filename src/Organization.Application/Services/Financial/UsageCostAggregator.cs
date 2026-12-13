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

    public UsageCostAggregate Aggregate(
        UsageCostAggregationQuery query,
        IEnumerable<UsageCostRecord> costs)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(costs);

        var matching = costs.Where(record => Matches(query, record)).ToArray();
        foreach (var record in matching)
        {
            ValidateFinancialRecord(record);
        }

        var records = new List<UsageCostRecord>();
        foreach (var group in matching.GroupBy(record => record.RequestId))
        {
            var first = group.First();
            if (group.Skip(1).Any(record => !Equivalent(first, record)))
            {
                throw new InvalidOperationException(
                    $"Conflicting financial records share request identity '{group.Key}'.");
            }

            records.Add(first);
        }

        records.Sort((left, right) => left.RequestId.CompareTo(right.RequestId));
        var currencyTotals = records
            .GroupBy(record => record.Currency, StringComparer.OrdinalIgnoreCase)
            .Select(group => CreateCurrencyAggregate(group.Key, group.ToArray()))
            .OrderBy(group => group.Currency, StringComparer.Ordinal)
            .ToArray();

        return new UsageCostAggregate(
            TotalUniqueRequestCount: records.Count,
            CalculatedRequestCount: records.Count(record => record.Status == UsageCostStatus.Calculated),
            KnownZeroRequestCount: records.Count(record => record.Status == UsageCostStatus.KnownZero),
            UnknownRequestCount: records.Count(IsUnknown),
            InvalidRequestCount: records.Count(IsInvalid),
            UnsupportedRequestCount: records.Count(IsUnsupported),
            UnauthorizedRequestCount: records.Count(record => record.Status == UsageCostStatus.UnauthorizedPricing),
            EstimatedRequestCount: records.Count(record => record.Status == UsageCostStatus.Estimated),
            CompleteFinancialExposureKnown: records.All(IsComplete),
            CurrencyTotals: Array.AsReadOnly(currencyTotals),
            Records: Array.AsReadOnly(records.ToArray()));
    }

    private static bool Matches(UsageCostAggregationQuery query, UsageCostRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return (!query.StartInclusive.HasValue || record.RequestOccurredAt >= query.StartInclusive.Value) &&
               (!query.EndExclusive.HasValue || record.RequestOccurredAt < query.EndExclusive.Value) &&
               (query.OrganizationIdentity is null || record.OrganizationIdentity == query.OrganizationIdentity) &&
               (query.EmployeeIdentity is null || record.EmployeeIdentity == query.EmployeeIdentity) &&
               (query.ExecutionId is null || record.ExecutionId == query.ExecutionId) &&
               (query.AssignmentId is null || record.AssignmentId == query.AssignmentId) &&
               (query.Provider is null || record.Provider == query.Provider) &&
               (query.ReportedModel is null || record.Model == query.ReportedModel) &&
               (query.ProcessingTier is null || record.ActualProcessingTier == query.ProcessingTier);
    }

    private static UsageCostCurrencyAggregate CreateCurrencyAggregate(
        string? currency,
        UsageCostRecord[] records)
    {
        var calculated = records.Where(record =>
            record.Status is UsageCostStatus.Calculated or UsageCostStatus.KnownZero).ToArray();
        var estimated = records.Where(record => record.Status == UsageCostStatus.Estimated).ToArray();
        decimal? calculatedSubtotal = calculated.Length == 0
            ? null
            : SumRequired(calculated);
        decimal? estimatedSubtotal = estimated.Length == 0 || estimated.Any(record => !record.TotalCost.HasValue)
            ? null
            : SumRequired(estimated);

        return new UsageCostCurrencyAggregate(
            Currency: currency,
            CalculatedRequestCount: records.Count(record => record.Status == UsageCostStatus.Calculated),
            KnownZeroRequestCount: records.Count(record => record.Status == UsageCostStatus.KnownZero),
            UnknownRequestCount: records.Count(IsUnknown),
            InvalidRequestCount: records.Count(IsInvalid),
            UnsupportedRequestCount: records.Count(IsUnsupported),
            UnauthorizedRequestCount: records.Count(record => record.Status == UsageCostStatus.UnauthorizedPricing),
            EstimatedRequestCount: estimated.Length,
            CalculatedSubtotal: calculatedSubtotal,
            EstimatedSubtotal: estimatedSubtotal,
            CompleteFinancialExposureKnown: records.All(IsComplete));
    }

    private static decimal SumRequired(UsageCostRecord[] records)
    {
        checked
        {
            return records.Sum(record => record.TotalCost!.Value);
        }
    }

    private static bool IsUnknown(UsageCostRecord record) =>
        record.Status is UsageCostStatus.Unknown or UsageCostStatus.MissingPricing or
            UsageCostStatus.IncompleteUsage or UsageCostStatus.Estimated;

    private static bool IsInvalid(UsageCostRecord record) =>
        record.Status is UsageCostStatus.InvalidUsage or UsageCostStatus.ArithmeticOverflow;

    private static bool IsUnsupported(UsageCostRecord record) =>
        record.Status is UsageCostStatus.UnsupportedPricing or UsageCostStatus.UnsupportedBillingEvidence or
            UsageCostStatus.AmbiguousPricing;

    private static bool IsComplete(UsageCostRecord record) =>
        record.Status is UsageCostStatus.Calculated or UsageCostStatus.KnownZero;

    private static bool Equivalent(UsageCostRecord left, UsageCostRecord right)
    {
        if (left with { CalculatedAt = default } != right with { CalculatedAt = default } ||
            left.CacheWriteRetentionTokens.Count != right.CacheWriteRetentionTokens.Count)
        {
            return false;
        }

        return left.CacheWriteRetentionTokens.All(pair =>
            right.CacheWriteRetentionTokens.TryGetValue(pair.Key, out var value) && pair.Value == value);
    }

    private static void ValidateFinancialRecord(UsageCostRecord record)
    {
        if (record.RequestId == Guid.Empty || !Enum.IsDefined(record.Status))
        {
            throw new InvalidOperationException("Financial record identity or status is invalid.");
        }

        if (record.TotalCost is < 0 || record.InputCost is < 0 || record.CachedInputCost is < 0 ||
            record.CacheWriteCost is < 0 || record.OutputCost is < 0)
        {
            throw new InvalidOperationException("Negative financial amounts are unsupported.");
        }

        if (record.Status is UsageCostStatus.Calculated or UsageCostStatus.KnownZero)
        {
            if (!record.TotalCost.HasValue || string.IsNullOrWhiteSpace(record.Currency) ||
                (record.Status == UsageCostStatus.KnownZero && record.TotalCost.Value != 0m))
            {
                throw new InvalidOperationException("Calculated and known-zero records require a consistent amount and currency.");
            }
        }
        else if (record.Status != UsageCostStatus.Estimated && record.TotalCost.HasValue)
        {
            throw new InvalidOperationException("Unknown, invalid, unsupported and unauthorized records cannot contain a total amount.");
        }

        if (record.TotalCost.HasValue && string.IsNullOrWhiteSpace(record.Currency))
        {
            throw new InvalidOperationException("A numeric amount requires a currency.");
        }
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
                or UsageCostStatus.Estimated
                or UsageCostStatus.KnownZero;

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