using Organization.Application.Interfaces.Financial;
using Organization.Contracts.Financial;

namespace Organization.Application.Services.Financial;

public sealed class UsageCostAggregator(
    IActualUsageCostCalculator actualCostCalculator)
    : IUsageCostAggregator
{
    private readonly IActualUsageCostCalculator _actualCostCalculator =
        actualCostCalculator ?? throw new ArgumentNullException(nameof(actualCostCalculator));

    public UsageCostSummary Aggregate(
        Guid executionId,
        IEnumerable<UsageCostRecord> costs)
    {
        ArgumentNullException.ThrowIfNull(costs);

        if (executionId == Guid.Empty)
        {
            throw new ArgumentException("Execution ID is required.", nameof(executionId));
        }

        var supplied = costs.ToArray();
        foreach (var record in supplied)
        {
            ArgumentNullException.ThrowIfNull(record);
            ValidateRecord(executionId, record);
            if (record.ExecutionId != executionId)
            {
                throw new InvalidOperationException("Usage record belongs to another execution.");
            }
        }

        var structurallyNormalized = supplied
            .GroupBy(record => record.RequestId)
            .Select(group =>
            {
                var candidates = group.ToArray();
                var first = candidates[0];
                return candidates.Skip(1).Any(record => !first.IsFinanciallyEquivalentTo(record))
                    ? AsInvalid(first, "Conflicting financial records share a request identity.")
                    : NormalizeRecord(first);
            })
            .ToArray();
        var currencies = structurallyNormalized.Where(record => record.TotalCost.HasValue)
            .Select(record => record.Currency!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var records = structurallyNormalized.Select(WithoutUsageProvenance).ToArray();

        var calculated = records.Where(record => record.Status == UsageCostStatus.Calculated).ToArray();
        var zero = records.Where(record => record.Status == UsageCostStatus.KnownZero).ToArray();
        var estimated = records.Where(record => record.Status == UsageCostStatus.Estimated).ToArray();

        if (currencies.Length > 1)
        {
            throw new InvalidOperationException("Cannot combine different currencies in the legacy summary.");
        }

        var actual = calculated.Concat(zero).ToArray();
        return new UsageCostSummary(
            ExecutionId: executionId,
            RequestCount: records.Length,
            CalculatedRequestCount: calculated.Length,
            EstimatedRequestCount: estimated.Length,
            UnknownCostRequestCount: records.Count(record =>
                record.Status is not (UsageCostStatus.Calculated or UsageCostStatus.KnownZero or UsageCostStatus.Estimated)),
            CalculatedSubtotal: SumOrNull(actual),
            EstimatedSubtotal: SumOrNull(estimated),
            ReportedCostSubtotal: SumOrNull(actual),
            AllRequestsPriced: false,
            AllRequestsCalculated: false,
            Currency: currencies.Length == 1 ? currencies[0].ToUpperInvariant() : null,
            Costs: Array.AsReadOnly(records));
    }

    public UsageCostAggregate Aggregate(
        UsageCostAggregationQuery query,
        IEnumerable<UsageCostRecord> costs)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(costs);
        return AggregateCore(query, null, costs, new HashSet<Guid>());
    }

    public UsageCostAggregate Aggregate(
        UsageCostAggregationQuery query,
        IEnumerable<Organization.Contracts.Usage.TokenUsageRecord> usage,
        IEnumerable<UsageCostRecord> costs) =>
        Aggregate(query, usage, costs, new HashSet<Guid>());

    public UsageCostAggregate Aggregate(
        UsageCostAggregationQuery query,
        IEnumerable<Organization.Contracts.Usage.TokenUsageRecord> usage,
        IEnumerable<UsageCostRecord> costs,
        IReadOnlySet<Guid> conflictingRequestIds)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(usage);
        ArgumentNullException.ThrowIfNull(costs);
        ArgumentNullException.ThrowIfNull(conflictingRequestIds);
        return AggregateCore(query, usage, costs, conflictingRequestIds);
    }

    private UsageCostAggregate AggregateCore(
        UsageCostAggregationQuery query,
        IEnumerable<Organization.Contracts.Usage.TokenUsageRecord>? usage,
        IEnumerable<UsageCostRecord> costs,
        IReadOnlySet<Guid> conflictingRequestIds)
    {
        var financialRecords = costs.ToArray();
        foreach (var record in financialRecords)
        {
            ArgumentNullException.ThrowIfNull(record);
        }

        var hasAuthoritativeUsagePopulation = usage is not null;
        UsageCostRecord[] records;

        if (usage is null)
        {
            records = financialRecords
                .GroupBy(record => record.RequestId)
                .Select(group =>
                {
                    var candidates = group.ToArray();
                    var selected = candidates.FirstOrDefault(record => Matches(query, record));
                    if (selected is null)
                    {
                        return null;
                    }

                    return candidates.Any(record => !selected.IsFinanciallyEquivalentTo(record))
                        ? AsInvalid(selected, "Conflicting financial records share a request identity.")
                        : NormalizeWithoutUsageEvidence(selected);
                })
                .Where(record => record is not null)
                .Select(record => record!)
                .ToArray();
        }
        else
        {
            var selectedUsage = usage
                .GroupBy(record => record.RequestId)
                .Where(group => group.Any(record => Matches(query, record)))
                .OrderBy(group => group.Key)
                .ToArray();
            var financialByRequest = financialRecords
                .GroupBy(record => record.RequestId)
                .ToDictionary(group => group.Key, group => group.ToArray());
            var covered = new List<UsageCostRecord>(selectedUsage.Length);

            foreach (var usageGroup in selectedUsage)
            {
                var expected = usageGroup.First(record => Matches(query, record));
                if (usageGroup.Count() != 1)
                {
                    covered.Add(CreateUnresolved(expected, UsageCostStatus.InvalidUsage,
                        "Multiple recorded usage entries share one request identity."));
                    continue;
                }

                if (conflictingRequestIds.Contains(expected.RequestId))
                {
                    covered.Add(CreateUnresolved(expected, UsageCostStatus.InvalidUsage,
                        "The financial recorder observed conflicting results for this request identity."));
                    continue;
                }

                if (!financialByRequest.TryGetValue(expected.RequestId, out var matches) || matches.Length == 0)
                {
                    covered.Add(CreateUnresolved(expected, UsageCostStatus.Unknown,
                        "No financial result is recorded for this usage request."));
                    continue;
                }

                var candidate = matches[0];
                if (matches.Skip(1).Any(record => !candidate.IsFinanciallyEquivalentTo(record)))
                {
                    covered.Add(CreateUnresolved(expected, UsageCostStatus.InvalidUsage,
                        "Conflicting financial results exist for this usage request."));
                    continue;
                }

                if (!FinancialUsageCostRecordValidator.MatchesUsage(expected, candidate, out var reason))
                {
                    covered.Add(CreateUnresolved(expected, UsageCostStatus.InvalidUsage,
                        $"Financial result failed identity or invariant validation: {reason}"));
                    continue;
                }

                if (candidate.Status is UsageCostStatus.Calculated or UsageCostStatus.KnownZero)
                {
                    if (candidate.CalculatedAt == default)
                    {
                        covered.Add(CreateUnresolved(expected, UsageCostStatus.InvalidUsage,
                            "A recorded actual result requires a non-default calculation timestamp."));
                        continue;
                    }

                    var authoritativeResult = _actualCostCalculator.Calculate(
                        expected,
                        candidate.CalculatedAt);

                    if (authoritativeResult.Status is not (UsageCostStatus.Calculated or UsageCostStatus.KnownZero))
                    {
                        var status = authoritativeResult.Status is UsageCostStatus.Estimated ||
                                     !Enum.IsDefined(authoritativeResult.Status)
                            ? UsageCostStatus.InvalidUsage
                            : authoritativeResult.Status;
                        covered.Add(CreateUnresolved(expected, status,
                            $"Authoritative calculation did not verify the recorded actual result: " +
                            $"{authoritativeResult.Reason ?? authoritativeResult.Status.ToString()}"));
                        continue;
                    }

                    if (!candidate.IsFinanciallyEquivalentTo(authoritativeResult))
                    {
                        covered.Add(CreateUnresolved(expected, UsageCostStatus.InvalidUsage,
                            "Recorded actual cost differs from the authoritative calculation."));
                        continue;
                    }
                }

                covered.Add(candidate);
            }

            records = covered.ToArray();
        }

        records = records
            .GroupBy(record => record.RequestId)
            .Select(group => group.All(group.First().IsFinanciallyEquivalentTo)
                ? group.First()
                : AsInvalid(group.First(), "Conflicting financial records share a request identity."))
            .OrderBy(record => record.RequestId)
            .ToArray();

        var currencyTotals = records
            .GroupBy(record => record.Currency, StringComparer.OrdinalIgnoreCase)
            .Select(group => CreateCurrencyAggregate(
                group.Key, group.ToArray(), hasAuthoritativeUsagePopulation))
            .OrderBy(group => group.Currency, StringComparer.Ordinal)
            .ToArray();

        var complete = hasAuthoritativeUsagePopulation && records.Length > 0 && records.All(IsComplete);
        return new UsageCostAggregate(
            TotalUniqueRequestCount: records.Length,
            CalculatedRequestCount: records.Count(record => record.Status == UsageCostStatus.Calculated),
            KnownZeroRequestCount: records.Count(record => record.Status == UsageCostStatus.KnownZero),
            UnknownRequestCount: records.Count(IsUnknown),
            InvalidRequestCount: records.Count(IsInvalid),
            UnsupportedRequestCount: records.Count(IsUnsupported),
            UnauthorizedRequestCount: records.Count(record => record.Status == UsageCostStatus.UnauthorizedPricing),
            EstimatedRequestCount: records.Count(record => record.Status == UsageCostStatus.Estimated),
            CompleteFinancialExposureKnown: complete,
            CurrencyTotals: Array.AsReadOnly(currencyTotals),
            Records: Array.AsReadOnly(records));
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

    private static bool Matches(
        UsageCostAggregationQuery query,
        Organization.Contracts.Usage.TokenUsageRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return (!query.StartInclusive.HasValue || record.StartedAt >= query.StartInclusive.Value) &&
               (!query.EndExclusive.HasValue || record.StartedAt < query.EndExclusive.Value) &&
               (query.OrganizationIdentity is null || record.OrganizationIdentity == query.OrganizationIdentity) &&
               (query.EmployeeIdentity is null || record.EmployeeIdentity == query.EmployeeIdentity) &&
               (query.ExecutionId is null || record.ExecutionId == query.ExecutionId) &&
               (query.AssignmentId is null || record.AssignmentId == query.AssignmentId) &&
               (query.Provider is null || record.Provider == query.Provider) &&
               (query.ReportedModel is null || record.ActualModel == query.ReportedModel) &&
               (query.ProcessingTier is null || record.ActualProcessingTier == query.ProcessingTier);
    }

    private static UsageCostCurrencyAggregate CreateCurrencyAggregate(
        string? currency,
        UsageCostRecord[] records,
        bool hasAuthoritativeUsagePopulation)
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
            CompleteFinancialExposureKnown: hasAuthoritativeUsagePopulation &&
                                           records.Length > 0 && records.All(IsComplete));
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
            UsageCostStatus.IncompleteUsage;

    private static bool IsInvalid(UsageCostRecord record) =>
        record.Status is UsageCostStatus.InvalidUsage or UsageCostStatus.ArithmeticOverflow;

    private static bool IsUnsupported(UsageCostRecord record) =>
        record.Status is UsageCostStatus.UnsupportedPricing or UsageCostStatus.UnsupportedBillingEvidence or
            UsageCostStatus.AmbiguousPricing;

    private static bool IsComplete(UsageCostRecord record) =>
        record.Status is UsageCostStatus.Calculated or UsageCostStatus.KnownZero;

    private static UsageCostRecord NormalizeWithoutUsageEvidence(UsageCostRecord record) =>
        WithoutUsageProvenance(NormalizeRecord(record));

    private static UsageCostRecord NormalizeRecord(UsageCostRecord record) =>
        FinancialUsageCostRecordValidator.TryValidate(record, out var reason)
            ? record
            : AsInvalid(record, reason);

    private static UsageCostRecord WithoutUsageProvenance(UsageCostRecord record) =>
        record.Status is UsageCostStatus.Calculated or UsageCostStatus.KnownZero
            ? AsUnverifiedActual(record)
            : record;

    private static UsageCostRecord AsUnverifiedActual(UsageCostRecord record) =>
        record with
        {
            InputCost = null,
            CachedInputCost = null,
            CacheWriteCost = null,
            OutputCost = null,
            TotalCost = null,
            Status = UsageCostStatus.Unknown,
            Reason = "Original recorded usage evidence is required to verify actual monetary provenance."
        };

    private static UsageCostRecord AsInvalid(UsageCostRecord record, string reason) =>
        record with
        {
            InputCost = null,
            CachedInputCost = null,
            CacheWriteCost = null,
            OutputCost = null,
            TotalCost = null,
            Status = UsageCostStatus.InvalidUsage,
            Reason = reason
        };

    private static UsageCostRecord CreateUnresolved(
        Organization.Contracts.Usage.TokenUsageRecord usage,
        UsageCostStatus status,
        string reason) =>
        new(
            usage.RequestId,
            usage.ExecutionId,
            usage.AssignmentId,
            usage.AgentName,
            usage.Provider,
            usage.ActualModel,
            null,
            usage.Currency,
            null,
            null,
            null,
            null,
            status,
            reason,
            default,
            usage.RequestedProcessingTier,
            usage.ActualProcessingTier,
            null,
            usage.RequestedModel,
            usage.OrganizationIdentity,
            usage.EmployeeIdentity,
            usage.PricingRegion,
            null,
            usage.ProviderRequestId,
            usage.ProviderCompletionId,
            usage.StartedAt,
            null,
            usage.MetadataEvidence)
        {
            CacheWriteRetentionTokens = usage.CacheWriteRetentionTokens
        };

    private static decimal? SumOrNull(UsageCostRecord[] records) =>
        records.Length == 0 ? null : SumRequired(records);

    private static void ValidateRecord(Guid executionId, UsageCostRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (record.RequestId == Guid.Empty)
        {
            throw new InvalidOperationException("Usage request ID is missing.");
        }

        if (record.ExecutionId != executionId)
        {
            throw new InvalidOperationException("Usage record belongs to another execution.");
        }
    }
}