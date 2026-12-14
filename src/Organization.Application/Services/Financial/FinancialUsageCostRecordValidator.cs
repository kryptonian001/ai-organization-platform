using Organization.Contracts.Financial;
using Organization.Contracts.Usage;

namespace Organization.Application.Services.Financial;

/// <summary>
/// Validates financial record structure and usage correlation. These checks do not independently
/// establish monetary calculation provenance or pricing authorization; the aggregator verifies
/// actual results by recalculating them through the authoritative calculator.
/// </summary>
public static class FinancialUsageCostRecordValidator
{
    public static bool MatchesUsage(
        TokenUsageRecord usage,
        UsageCostRecord cost,
        out string reason)
    {
        ArgumentNullException.ThrowIfNull(usage);
        ArgumentNullException.ThrowIfNull(cost);

        if (!TryValidate(cost, out reason))
        {
            return false;
        }

        if (usage.RequestId != cost.RequestId ||
            usage.ExecutionId != cost.ExecutionId ||
            usage.AssignmentId != cost.AssignmentId ||
            !string.Equals(usage.AgentName, cost.AgentName, StringComparison.Ordinal) ||
            !string.Equals(usage.Provider, cost.Provider, StringComparison.Ordinal) ||
            !string.Equals(usage.RequestedModel, cost.RequestedModel, StringComparison.Ordinal) ||
            !string.Equals(usage.ActualModel, cost.Model, StringComparison.Ordinal) ||
            !string.Equals(usage.RequestedProcessingTier, cost.RequestedProcessingTier, StringComparison.Ordinal) ||
            !string.Equals(usage.ActualProcessingTier, cost.ActualProcessingTier, StringComparison.Ordinal) ||
            !string.Equals(usage.OrganizationIdentity, cost.OrganizationIdentity, StringComparison.Ordinal) ||
            !string.Equals(usage.EmployeeIdentity, cost.EmployeeIdentity, StringComparison.Ordinal) ||
            !string.Equals(usage.PricingRegion, cost.PricingRegion, StringComparison.Ordinal) ||
            !string.Equals(usage.Currency, cost.Currency, StringComparison.Ordinal) ||
            !string.Equals(usage.ProviderRequestId, cost.ProviderRequestId, StringComparison.Ordinal) ||
            !string.Equals(usage.ProviderCompletionId, cost.ProviderCompletionId, StringComparison.Ordinal) ||
            usage.StartedAt != cost.RequestOccurredAt ||
            usage.MetadataEvidence != cost.BillingEvidence ||
            !UsageEvidenceMatches(usage) ||
            !RetentionEvidenceMatches(usage.CacheWriteRetentionTokens, cost.CacheWriteRetentionTokens))
        {
            reason = "Financial and usage request identities or evidence differ.";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    public static bool TryValidate(UsageCostRecord cost, out string reason)
    {
        ArgumentNullException.ThrowIfNull(cost);

        if (cost.RequestId == Guid.Empty ||
            !Enum.IsDefined(cost.Status) ||
            !Enum.IsDefined(cost.ReconciliationStatus))
        {
            reason = "Financial request identity, cost status, or reconciliation status is invalid.";
            return false;
        }

        if (cost.TotalCost is < 0 || cost.InputCost is < 0 || cost.CachedInputCost is < 0 ||
            cost.CacheWriteCost is < 0 || cost.OutputCost is < 0)
        {
            reason = "Negative monetary amounts are invalid.";
            return false;
        }

        if (cost.Status is UsageCostStatus.Calculated or UsageCostStatus.KnownZero)
        {
            if (!HasValidCurrency(cost.Currency) || cost.PricingId is null ||
                string.IsNullOrWhiteSpace(cost.Provider) || string.IsNullOrWhiteSpace(cost.Model) ||
                string.IsNullOrWhiteSpace(cost.PricingRegion) || string.IsNullOrWhiteSpace(cost.BillingProfile) ||
                cost.InputCost is null || cost.CachedInputCost is null || cost.CacheWriteCost is null ||
                cost.OutputCost is null || cost.TotalCost is null ||
                !HasCompleteBillingEvidence(cost.BillingEvidence, cost.CacheWriteRetentionTokens))
            {
                reason = "A complete calculated record requires explicit pricing, currency, categories, and supported evidence.";
                return false;
            }

            try
            {
                checked
                {
                    var categoryTotal = cost.InputCost.Value + cost.CachedInputCost.Value +
                                        cost.CacheWriteCost.Value + cost.OutputCost.Value;
                    if (categoryTotal != cost.TotalCost.Value)
                    {
                        reason = "Monetary categories do not equal the total amount.";
                        return false;
                    }
                }
            }
            catch (OverflowException)
            {
                reason = "Monetary category arithmetic overflowed.";
                return false;
            }

            if ((cost.Status == UsageCostStatus.KnownZero && cost.TotalCost.Value != 0m) ||
                (cost.Status == UsageCostStatus.Calculated && cost.TotalCost.Value <= 0m))
            {
                reason = "Calculated and known-zero statuses contradict the monetary total.";
                return false;
            }
        }
        else if (cost.Status == UsageCostStatus.Estimated)
        {
            if (cost.TotalCost is null || !HasValidCurrency(cost.Currency))
            {
                reason = "An estimate requires a nonnegative amount and explicit currency.";
                return false;
            }

            try
            {
                checked
                {
                    var categoryTotal = (cost.InputCost ?? 0m) + (cost.CachedInputCost ?? 0m) +
                                        (cost.CacheWriteCost ?? 0m) + (cost.OutputCost ?? 0m);
                    if (categoryTotal != cost.TotalCost.Value)
                    {
                        reason = "Estimated monetary categories do not equal the total amount.";
                        return false;
                    }
                }
            }
            catch (OverflowException)
            {
                reason = "Estimated monetary category arithmetic overflowed.";
                return false;
            }
        }
        else if (cost.TotalCost.HasValue || cost.InputCost.HasValue || cost.CachedInputCost.HasValue ||
                 cost.CacheWriteCost.HasValue || cost.OutputCost.HasValue)
        {
            reason = "Unpriced financial statuses cannot contain monetary amounts.";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    internal static bool HasValidRetentionEvidenceStates(
        IReadOnlyDictionary<string, BillingTokenEvidence> retentionTokens)
    {
        ArgumentNullException.ThrowIfNull(retentionTokens);

        return retentionTokens.Values.All(evidence =>
            evidence is not null &&
            Enum.IsDefined(evidence.Status) &&
            Enum.IsDefined(evidence.Source) &&
            evidence.Status is not (BillingEvidenceStatus.Invalid or BillingEvidenceStatus.Inconsistent or
                BillingEvidenceStatus.Unsupported) &&
            evidence.Value is not < 0 &&
            (evidence.Status == BillingEvidenceStatus.Available
                ? evidence.Value.HasValue && evidence.Source == BillingEvidenceSource.VerifiedRawProviderResponse
                : !evidence.Value.HasValue));
    }

    private static bool HasCompleteBillingEvidence(
        BillingMetadataEvidence? evidence,
        IReadOnlyDictionary<string, BillingTokenEvidence> retentionTokens)
    {
        if (evidence is null || evidence.MetadataStatus != BillingEvidenceStatus.Available ||
            evidence.ProviderUsageObserved != true || !IsSupportedSource(evidence.Source) ||
            !Enum.IsDefined(evidence.StreamingTerminalStatus) ||
            evidence.StreamingTerminalStatus is BillingEvidenceStatus.Invalid or BillingEvidenceStatus.Inconsistent ||
            !HasValidRetentionEvidenceStates(retentionTokens))
        {
            return false;
        }

        if (!TryGetCount(evidence.Input, out var input) ||
            !TryGetCount(evidence.Output, out var output) ||
            !TryGetCount(evidence.Total, out var total) ||
            !TryGetCount(evidence.CachedInput, out var cached) ||
            !TryGetCount(evidence.CacheWrite, out var cacheWrite) ||
            evidence.CacheWrite!.Source != BillingEvidenceSource.VerifiedRawProviderResponse)
        {
            return false;
        }

        try
        {
            checked
            {
                if (input + output != total || cached + cacheWrite > input)
                {
                    return false;
                }
            }
        }
        catch (OverflowException)
        {
            return false;
        }

        if (evidence.Reasoning is { } reasoning &&
            (!Enum.IsDefined(reasoning.Status) || !Enum.IsDefined(reasoning.Source) ||
             reasoning.Status is BillingEvidenceStatus.Invalid or BillingEvidenceStatus.Inconsistent ||
             (reasoning.Status == BillingEvidenceStatus.Available &&
              (reasoning.Value is null || reasoning.Value < 0 || reasoning.Value > output ||
               !IsSupportedSource(reasoning.Source))) ||
             (reasoning.Status != BillingEvidenceStatus.Available && reasoning.Value.HasValue)))
        {
            return false;
        }

        if (retentionTokens.Keys.Any(key =>
                key is not (nameof(CacheWriteRetention.ThirtyMinutes) or nameof(CacheWriteRetention.TwelveHours))))
        {
            return false;
        }

        if (cacheWrite > 0)
        {
            return retentionTokens.Count == 1 &&
                   retentionTokens.TryGetValue(nameof(CacheWriteRetention.ThirtyMinutes), out var retention) &&
                   retention.Status == BillingEvidenceStatus.Available &&
                   retention.Value == cacheWrite;
        }

        return retentionTokens.Values.All(evidence => evidence.Value is null or 0);
    }

    private static bool TryGetCount(BillingTokenEvidence? evidence, out long value)
    {
        value = 0;
        if (evidence is null || evidence.Status != BillingEvidenceStatus.Available ||
            evidence.Value is not long count || count < 0 || !Enum.IsDefined(evidence.Source) ||
            !IsSupportedSource(evidence.Source))
        {
            return false;
        }

        value = count;
        return true;
    }

    private static bool IsSupportedSource(BillingEvidenceSource source) =>
        source is BillingEvidenceSource.NativeSdk or BillingEvidenceSource.MicrosoftExtensionsAi or
            BillingEvidenceSource.VerifiedRawProviderResponse;

    private static bool HasValidCurrency(string? currency) =>
        currency is { Length: 3 } && currency.All(char.IsAsciiLetter);

    private static bool UsageEvidenceMatches(TokenUsageRecord usage)
    {
        var evidence = usage.MetadataEvidence;
        if (evidence is null)
        {
            return usage.InputTokens is null && usage.OutputTokens is null && usage.TotalTokens is null &&
                   usage.CachedInputTokens is null && usage.CacheWriteTokens is null && usage.ReasoningTokens is null;
        }

        return MatchesEvidenceValue(evidence.Input, usage.InputTokens) &&
               MatchesEvidenceValue(evidence.Output, usage.OutputTokens) &&
               MatchesEvidenceValue(evidence.Total, usage.TotalTokens) &&
               MatchesEvidenceValue(evidence.CachedInput, usage.CachedInputTokens) &&
               MatchesEvidenceValue(evidence.CacheWrite, usage.CacheWriteTokens) &&
               MatchesEvidenceValue(evidence.Reasoning, usage.ReasoningTokens);
    }

    private static bool MatchesEvidenceValue(BillingTokenEvidence? evidence, long? recordedValue) =>
        evidence is null
            ? recordedValue is null
            : evidence.Status == BillingEvidenceStatus.Available
                ? evidence.Value == recordedValue
                : !evidence.Value.HasValue && !recordedValue.HasValue;

    private static bool RetentionEvidenceMatches(
        IReadOnlyDictionary<string, BillingTokenEvidence> usage,
        IReadOnlyDictionary<string, BillingTokenEvidence> cost) =>
        usage.Count == cost.Count && usage.All(pair =>
            cost.TryGetValue(pair.Key, out var value) && pair.Value == value);
}
