using Organization.Application.Interfaces.Financial;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;

namespace Organization.Application.Services.Financial;

public sealed class ActualUsageCostCalculator(
    IModelPricingCatalog pricingCatalog)
    : IActualUsageCostCalculator
{
    private const decimal TokensPerMillion = 1_000_000m;

    public UsageCostRecord Calculate(
        TokenUsageRecord usage,
        DateTimeOffset calculatedAt)
    {
        ArgumentNullException.ThrowIfNull(usage);

        if (calculatedAt == default)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.InvalidUsage,
                "Calculation time is required.");
        }

        var evidence = usage.MetadataEvidence;
        if (evidence is null)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.Unknown,
                "Billing metadata evidence was not recorded.");
        }

        if (!Enum.IsDefined(evidence.MetadataStatus) ||
            !Enum.IsDefined(evidence.StreamingTerminalStatus) ||
            !Enum.IsDefined(evidence.Source))
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.InvalidUsage,
                "Billing metadata contains an unknown evidence state or source.");
        }

        var invalid = evidence.MetadataStatus is BillingEvidenceStatus.Invalid or BillingEvidenceStatus.Inconsistent;
        if (invalid || HasInvalidEvidence(evidence) || HasInvalidAvailableEvidence(evidence) ||
            (evidence.MetadataStatus == BillingEvidenceStatus.Available &&
             evidence.Source is BillingEvidenceSource.Unavailable or BillingEvidenceSource.VerifiedResponseHeader))
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.InvalidUsage,
                "Recorded billing evidence is invalid or inconsistent.");
        }

        if (evidence.MetadataStatus == BillingEvidenceStatus.Unsupported ||
            HasUnsupportedRequiredEvidence(evidence))
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.UnsupportedBillingEvidence,
                "Required billing evidence is unsupported.");
        }

        if (evidence.MetadataStatus != BillingEvidenceStatus.Available ||
            evidence.Source == BillingEvidenceSource.Unavailable ||
            evidence.ProviderUsageObserved is null)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.Unknown,
                "Required billing evidence is missing, ambiguous or unavailable.");
        }

        if (evidence.ProviderUsageObserved == false)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.InvalidUsage,
                "Billing metadata claims token values without observed provider usage.");
        }

        if (usage.IsStreaming &&
            evidence.StreamingTerminalStatus != BillingEvidenceStatus.Available)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.Unknown,
                "Successful stream enumeration does not establish terminal billing evidence.");
        }

        if (!TryGetAvailable(evidence.Input, out var input) ||
            !TryGetAvailable(evidence.Output, out var output) ||
            !TryGetAvailable(evidence.Total, out var total) ||
            !TryGetAvailable(evidence.CachedInput, out var cached) ||
            !TryGetAvailable(evidence.CacheWrite, out var cacheWrite))
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.Unknown,
                "Input, output, total, cached-input and cache-write evidence are all required.");
        }

        if (evidence.CacheWrite!.Source != BillingEvidenceSource.VerifiedRawProviderResponse)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.UnsupportedBillingEvidence,
                "Cache-write usage requires a verified raw-provider evidence source.");
        }

        if (usage.InputTokens != input ||
            usage.OutputTokens != output ||
            usage.TotalTokens != total ||
            usage.CachedInputTokens != cached ||
            usage.CacheWriteTokens != cacheWrite)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.InvalidUsage,
                "Recorded token counts conflict with their billing evidence.");
        }

        if (input < 0 || output < 0 || total < 0 || cached < 0 || cacheWrite < 0 ||
            (usage.ReasoningTokens is < 0))
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.InvalidUsage,
                "Token counts cannot be negative.");
        }

        if (usage.ReasoningTokens.HasValue && evidence.Reasoning is null)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.InvalidUsage,
                "A recorded reasoning count has no supporting billing evidence.");
        }

        if (evidence.Reasoning is { } reasoningEvidence)
        {
            if (!Enum.IsDefined(reasoningEvidence.Status) || !Enum.IsDefined(reasoningEvidence.Source) ||
                reasoningEvidence.Status is BillingEvidenceStatus.Invalid or BillingEvidenceStatus.Inconsistent ||
                (reasoningEvidence.Status == BillingEvidenceStatus.Available &&
                 (reasoningEvidence.Value is null || reasoningEvidence.Value < 0 ||
                  reasoningEvidence.Source is BillingEvidenceSource.Unavailable or BillingEvidenceSource.VerifiedResponseHeader)) ||
                (reasoningEvidence.Status != BillingEvidenceStatus.Available && reasoningEvidence.Value.HasValue) ||
                reasoningEvidence.Value != usage.ReasoningTokens)
            {
                return Unpriced(usage, calculatedAt, UsageCostStatus.InvalidUsage,
                    "Recorded reasoning tokens conflict with their billing evidence.");
            }
        }

        try
        {
            checked
            {
                if (input + output != total)
                {
                    return Unpriced(usage, calculatedAt, UsageCostStatus.InvalidUsage,
                        "Reported total does not equal input plus output tokens.");
                }

                if (cached + cacheWrite > input)
                {
                    return Unpriced(usage, calculatedAt, UsageCostStatus.InvalidUsage,
                        "Cached and cache-write input subsets exceed total input.");
                }
            }
        }
        catch (OverflowException)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.InvalidUsage,
                "Token arithmetic overflowed while validating billing evidence.");
        }

        if (usage.ReasoningTokens is long reasoning && reasoning > output)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.InvalidUsage,
                "Reasoning tokens exceed output tokens.");
        }

        if (usage.ActualModel is null || string.IsNullOrWhiteSpace(usage.ActualModel))
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.IncompleteUsage,
                "Reported model identity is unavailable.");
        }

        if (usage.ActualProcessingTier is null || string.IsNullOrWhiteSpace(usage.ActualProcessingTier))
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.IncompleteUsage,
                "Reported processing tier is unavailable.");
        }

        if (usage.PricingRegion is null || string.IsNullOrWhiteSpace(usage.PricingRegion) ||
            usage.Currency is null || string.IsNullOrWhiteSpace(usage.Currency))
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.IncompleteUsage,
                "Pricing region and currency must be explicit.");
        }

        if (!TryValidateCacheWriteRetention(usage, cacheWrite, out var retention, out var retentionStatus, out var retentionReason))
        {
            return Unpriced(usage, calculatedAt, retentionStatus, retentionReason);
        }

        var resolution = pricingCatalog.Resolve(new ModelPricingQuery(
            usage.Provider,
            usage.ActualModel,
            usage.ActualProcessingTier,
            usage.PricingRegion,
            usage.Currency,
            input,
            usage.StartedAt,
            PricingPurpose.Execution));

        if (resolution.Status == PricingResolutionStatus.Unauthorized)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.UnauthorizedPricing,
                "The resolved pricing snapshot is not authorized for execution.");
        }

        if (resolution.Status == PricingResolutionStatus.Ambiguous)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.AmbiguousPricing,
                "More than one pricing snapshot matches the recorded request context.");
        }

        if (resolution.Status != PricingResolutionStatus.Found || resolution.Snapshot is null)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.MissingPricing,
                "No approved pricing snapshot matches the recorded request context.");
        }

        var snapshot = resolution.Snapshot;
        if (snapshot.BillingProfile != PricingBillingProfile.StandardTextTokens ||
            snapshot.InputPricePerMillionTokens is null ||
            snapshot.CachedInputPricePerMillionTokens is null ||
            snapshot.OutputPricePerMillionTokens is null)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.UnsupportedPricing,
                "The resolved snapshot does not contain the supported billing profile rates.", snapshot);
        }

        decimal? cacheWriteRate = null;
        if (cacheWrite > 0)
        {
            if (retention != CacheWriteRetention.ThirtyMinutes)
            {
                return Unpriced(usage, calculatedAt, UsageCostStatus.UnauthorizedPricing,
                    "Only explicitly evidenced thirty-minute cache writes are authorized.", snapshot);
            }

            var cachePrice = snapshot.FindCacheWritePrice(retention);
            if (cachePrice.Status == CacheWritePriceStatus.Unsupported)
            {
                return Unpriced(usage, calculatedAt, UsageCostStatus.UnauthorizedPricing,
                    "The recorded cache-write retention is not authorized.", snapshot);
            }

            if (cachePrice.Status != CacheWritePriceStatus.Found || cachePrice.PricePerMillionTokens is null)
            {
                return Unpriced(usage, calculatedAt, UsageCostStatus.UnsupportedPricing,
                    "Pricing for the verified cache-write retention is unavailable.", snapshot);
            }

            cacheWriteRate = cachePrice.PricePerMillionTokens;
        }

        try
        {
            checked
            {
                var ordinaryTokens = input - cached - cacheWrite;
                var ordinaryCost = ordinaryTokens * snapshot.InputPricePerMillionTokens.Value / TokensPerMillion;
                var cachedCost = cached * snapshot.CachedInputPricePerMillionTokens.Value / TokensPerMillion;
                var cacheWriteCost = cacheWrite == 0
                    ? 0m
                    : cacheWrite * cacheWriteRate!.Value / TokensPerMillion;
                var outputCost = output * snapshot.OutputPricePerMillionTokens.Value / TokensPerMillion;
                var totalCost = ordinaryCost + cachedCost + cacheWriteCost + outputCost;

                return CreateRecord(
                    usage,
                    calculatedAt,
                    totalCost == 0m ? UsageCostStatus.KnownZero : UsageCostStatus.Calculated,
                    totalCost == 0m ? "Complete supported token evidence calculates to zero under the approved pricing snapshot." : null,
                    snapshot,
                    ordinaryCost,
                    cachedCost,
                    cacheWriteCost,
                    outputCost,
                    totalCost);
            }
        }
        catch (OverflowException)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.ArithmeticOverflow,
                "Financial arithmetic exceeded the supported decimal range.", snapshot);
        }
    }

    private static bool TryGetAvailable(BillingTokenEvidence? evidence, out long value)
    {
        value = 0;
        if (evidence is null || evidence.Status != BillingEvidenceStatus.Available ||
            evidence.Value is not long count ||
            evidence.Source is BillingEvidenceSource.Unavailable or BillingEvidenceSource.VerifiedResponseHeader ||
            !Enum.IsDefined(evidence.Status) || !Enum.IsDefined(evidence.Source))
        {
            return false;
        }

        value = count;
        return true;
    }

    private static bool HasInvalidEvidence(BillingMetadataEvidence evidence) =>
        new[] { evidence.Input, evidence.Output, evidence.Total, evidence.CachedInput, evidence.CacheWrite, evidence.Reasoning }
            .Any(item => item is not null &&
                (!Enum.IsDefined(item.Status) || !Enum.IsDefined(item.Source) ||
                 item.Status is BillingEvidenceStatus.Invalid or BillingEvidenceStatus.Inconsistent ||
                 (item.Status == BillingEvidenceStatus.Available && !item.Value.HasValue) ||
                 (item.Status != BillingEvidenceStatus.Available && item.Value.HasValue)));

    private static bool HasInvalidAvailableEvidence(BillingMetadataEvidence evidence) =>
        new[] { evidence.Input, evidence.Output, evidence.Total, evidence.CachedInput, evidence.CacheWrite, evidence.Reasoning }
            .Any(item => item?.Status == BillingEvidenceStatus.Available &&
                (item.Value is null || item.Value < 0 ||
                 item.Source is BillingEvidenceSource.Unavailable or BillingEvidenceSource.VerifiedResponseHeader));

    private static bool HasUnsupportedRequiredEvidence(BillingMetadataEvidence evidence) =>
        evidence.Input?.Status == BillingEvidenceStatus.Unsupported ||
        evidence.Output?.Status == BillingEvidenceStatus.Unsupported ||
        evidence.Total?.Status == BillingEvidenceStatus.Unsupported ||
        evidence.CachedInput?.Status == BillingEvidenceStatus.Unsupported ||
        evidence.CacheWrite?.Status == BillingEvidenceStatus.Unsupported;

    private static bool TryValidateCacheWriteRetention(
        TokenUsageRecord usage,
        long cacheWrite,
        out CacheWriteRetention retention,
        out UsageCostStatus status,
        out string reason)
    {
        retention = default;
        status = UsageCostStatus.Unknown;
        reason = "Cache-write retention evidence is unavailable.";

        foreach (var pair in usage.CacheWriteRetentionTokens)
        {
            if (pair.Key is not (nameof(CacheWriteRetention.ThirtyMinutes) or nameof(CacheWriteRetention.TwelveHours)))
            {
                status = UsageCostStatus.UnsupportedBillingEvidence;
                reason = "Cache-write retention evidence uses a noncanonical or unsupported category.";
                return false;
            }

            var retentionEvidence = pair.Value;
            if (retentionEvidence is null || !Enum.IsDefined(retentionEvidence.Status) ||
                !Enum.IsDefined(retentionEvidence.Source) ||
                retentionEvidence.Status is BillingEvidenceStatus.Invalid or BillingEvidenceStatus.Inconsistent ||
                retentionEvidence.Status == BillingEvidenceStatus.Unsupported ||
                retentionEvidence.Value is < 0 ||
                (retentionEvidence.Value.HasValue && retentionEvidence.Status != BillingEvidenceStatus.Available) ||
                (retentionEvidence.Status == BillingEvidenceStatus.Available &&
                 retentionEvidence.Source != BillingEvidenceSource.VerifiedRawProviderResponse))
            {
                status = UsageCostStatus.InvalidUsage;
                reason = "Retention-specific evidence is invalid or has unsupported provenance.";
                return false;
            }
        }

        if (cacheWrite == 0)
        {
            if (usage.CacheWriteRetentionTokens.Values.Any(item => item.Value is > 0))
            {
                status = UsageCostStatus.InvalidUsage;
                reason = "Retention-specific evidence conflicts with zero total cache writes.";
                return false;
            }

            return true;
        }

        if (usage.CacheWriteRetentionTokens.Count == 0)
        {
            return false;
        }

        if (usage.CacheWriteRetentionTokens.Count != 1)
        {
            status = UsageCostStatus.UnsupportedBillingEvidence;
            reason = "Cache-write retention evidence is ambiguous.";
            return false;
        }

        var item = usage.CacheWriteRetentionTokens.Single();
        if (item.Value is null || !Enum.IsDefined(item.Value.Status) || !Enum.IsDefined(item.Value.Source) ||
            item.Value.Status is BillingEvidenceStatus.Invalid or BillingEvidenceStatus.Inconsistent)
        {
            status = UsageCostStatus.InvalidUsage;
            reason = "Cache-write retention evidence has an invalid state or source.";
            return false;
        }

        if (item.Key != nameof(CacheWriteRetention.ThirtyMinutes) &&
            item.Key != nameof(CacheWriteRetention.TwelveHours))
        {
            status = UsageCostStatus.UnsupportedBillingEvidence;
            reason = "Cache-write retention evidence uses a noncanonical or unsupported category.";
            return false;
        }

        retention = item.Key == nameof(CacheWriteRetention.ThirtyMinutes)
            ? CacheWriteRetention.ThirtyMinutes
            : CacheWriteRetention.TwelveHours;

        if (retention != CacheWriteRetention.ThirtyMinutes)
        {
            status = UsageCostStatus.UnauthorizedPricing;
            reason = "Twelve-hour cache-write pricing is not authorized.";
            return false;
        }

        if (item.Value.Status is BillingEvidenceStatus.Invalid or BillingEvidenceStatus.Inconsistent ||
            item.Value.Value is < 0 || (item.Value.Value.HasValue && item.Value.Value != cacheWrite))
        {
            status = UsageCostStatus.InvalidUsage;
            reason = "Retention-specific cache-write evidence is invalid or inconsistent.";
            return false;
        }

        if (item.Value.Status != BillingEvidenceStatus.Available || !item.Value.Value.HasValue)
        {
            if (item.Value.Value.HasValue)
            {
                status = UsageCostStatus.InvalidUsage;
                reason = "Unavailable retention evidence cannot contain a token count.";
                return false;
            }

            reason = "Cache-write retention evidence is missing or unavailable.";
            return false;
        }

        if (item.Value.Source != BillingEvidenceSource.VerifiedRawProviderResponse)
        {
            status = UsageCostStatus.UnsupportedBillingEvidence;
            reason = "Cache-write retention must come from verified raw-provider evidence.";
            return false;
        }

        return true;
    }

    private static UsageCostRecord Unpriced(
        TokenUsageRecord usage,
        DateTimeOffset calculatedAt,
        UsageCostStatus status,
        string reason,
        ModelPricingSnapshot? snapshot = null) =>
        CreateRecord(usage, calculatedAt, status, reason, snapshot, null, null, null, null, null);

    private static UsageCostRecord CreateRecord(
        TokenUsageRecord usage,
        DateTimeOffset calculatedAt,
        UsageCostStatus status,
        string? reason,
        ModelPricingSnapshot? snapshot,
        decimal? ordinaryInputCost,
        decimal? cachedInputCost,
        decimal? cacheWriteCost,
        decimal? outputCost,
        decimal? totalCost)
    {
        return new UsageCostRecord(
            usage.RequestId,
            usage.ExecutionId,
            usage.AssignmentId,
            usage.AgentName,
            usage.Provider,
            usage.ActualModel,
            snapshot?.PricingId,
            snapshot?.Currency ?? usage.Currency,
            ordinaryInputCost,
            cachedInputCost,
            outputCost,
            totalCost,
            status,
            reason,
            calculatedAt,
            usage.RequestedProcessingTier,
            usage.ActualProcessingTier,
            snapshot?.ProcessingTier,
            usage.RequestedModel,
            usage.OrganizationIdentity,
            usage.EmployeeIdentity,
            snapshot?.Region ?? usage.PricingRegion,
            snapshot?.BillingProfile.ToString(),
            usage.ProviderRequestId,
            usage.ProviderCompletionId,
            usage.StartedAt,
            cacheWriteCost,
            usage.MetadataEvidence,
            UsageCostReconciliationStatus.NotReconciled)
        {
            CacheWriteRetentionTokens = usage.CacheWriteRetentionTokens
        };
    }
}
