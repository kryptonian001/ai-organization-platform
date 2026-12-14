using Organization.Application.Interfaces.Financial;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;

namespace Organization.Application.Services.Financial;

public sealed class EstimatedUsageCostCalculator : IEstimatedUsageCostCalculator
{
    private const decimal TokensPerMillion = 1_000_000m;
    private readonly IModelPricingCatalog _pricingCatalog;

    public EstimatedUsageCostCalculator(IModelPricingCatalog pricingCatalog)
    {
        _pricingCatalog = pricingCatalog ?? throw new ArgumentNullException(nameof(pricingCatalog));
    }

    public UsageCostRecord Calculate(TokenUsageRecord usage, DateTimeOffset calculatedAt)
    {
        ArgumentNullException.ThrowIfNull(usage);

        if (usage.RequestId == Guid.Empty || usage.StartedAt == default || calculatedAt == default ||
            !Enum.IsDefined(usage.Status))
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.InvalidUsage,
                "Request identity, request time, calculation time, or execution status is invalid.");
        }

        if (string.IsNullOrWhiteSpace(usage.Provider))
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.IncompleteUsage,
                "Provider identity is unavailable.");
        }

        if (usage.InputTokens is null || usage.OutputTokens is null)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.IncompleteUsage,
                "Recorded input and output token counts are required for an estimate.");
        }

        if (usage.InputTokens < 0 || usage.OutputTokens < 0 || usage.TotalTokens is < 0 ||
            usage.CachedInputTokens is < 0 || usage.CacheWriteTokens is < 0 || usage.ReasoningTokens is < 0)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.InvalidUsage,
                "Recorded token counts cannot be negative.");
        }

        var inputTokens = usage.InputTokens.Value;
        var outputTokens = usage.OutputTokens.Value;
        try
        {
            checked
            {
                if (usage.TotalTokens is long totalTokens && inputTokens + outputTokens != totalTokens)
                {
                    return Unpriced(usage, calculatedAt, UsageCostStatus.InvalidUsage,
                        "Available total tokens do not equal input plus output tokens.");
                }

                if (usage.CachedInputTokens is long cached && cached > inputTokens)
                {
                    return Unpriced(usage, calculatedAt, UsageCostStatus.InvalidUsage,
                        "Cached input exceeds total input.");
                }

                if (usage.CacheWriteTokens is long cacheWrite && cacheWrite > inputTokens)
                {
                    return Unpriced(usage, calculatedAt, UsageCostStatus.InvalidUsage,
                        "Cache-write input exceeds total input.");
                }

                if (usage.CachedInputTokens is long cachedCount &&
                    usage.CacheWriteTokens is long cacheWriteCount &&
                    cachedCount + cacheWriteCount > inputTokens)
                {
                    return Unpriced(usage, calculatedAt, UsageCostStatus.InvalidUsage,
                        "Cached and cache-write input subsets exceed total input.");
                }
            }
        }
        catch (OverflowException)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.InvalidUsage,
                "Token arithmetic overflowed while validating recorded usage.");
        }

        if (usage.ReasoningTokens is long reasoningTokens && reasoningTokens > outputTokens)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.InvalidUsage,
                "Reasoning tokens exceed output tokens.");
        }

        if (!TryValidateBillingEvidence(usage, out var evidenceStatus, out var evidenceReason))
        {
            return Unpriced(usage, calculatedAt, evidenceStatus, evidenceReason);
        }

        if (!TryValidateRetentionEvidence(usage, out var retention, out evidenceStatus, out evidenceReason))
        {
            return Unpriced(usage, calculatedAt, evidenceStatus, evidenceReason);
        }

        var observedModelAvailable = !string.IsNullOrWhiteSpace(usage.ActualModel);
        var pricingModel = observedModelAvailable ? usage.ActualModel! : usage.RequestedModel;
        if (string.IsNullOrWhiteSpace(pricingModel))
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.IncompleteUsage,
                "Neither an observed nor requested pricing model is available.");
        }

        var observedTierAvailable = !string.IsNullOrWhiteSpace(usage.ActualProcessingTier);
        var pricingTier = observedTierAvailable ? usage.ActualProcessingTier! : usage.RequestedProcessingTier;
        if (string.IsNullOrWhiteSpace(pricingTier))
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.IncompleteUsage,
                "Neither an observed nor requested processing tier is available.");
        }

        if (!ProcessingTiers.IsSupported(pricingTier))
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.UnsupportedPricing,
                "The selected processing tier is unsupported.");
        }

        if (string.IsNullOrWhiteSpace(usage.PricingRegion) || string.IsNullOrWhiteSpace(usage.Currency))
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.IncompleteUsage,
                "An explicit pricing region and currency are required.");
        }

        if (!string.Equals(usage.Currency, "USD", StringComparison.Ordinal))
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.UnsupportedPricing,
                "Only USD estimation pricing is supported.");
        }

        var resolution = _pricingCatalog.Resolve(new ModelPricingQuery(
            usage.Provider,
            pricingModel,
            pricingTier,
            usage.PricingRegion,
            usage.Currency,
            inputTokens,
            usage.StartedAt,
            PricingPurpose.Estimation));

        if (resolution.Status == PricingResolutionStatus.Unauthorized)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.UnauthorizedPricing,
                "The selected snapshot is not authorized for estimation.");
        }

        if (resolution.Status == PricingResolutionStatus.Ambiguous)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.AmbiguousPricing,
                "More than one pricing snapshot matches the recorded request context.");
        }

        if (resolution.Status != PricingResolutionStatus.Found || resolution.Snapshot is null)
        {
            return Unpriced(usage, calculatedAt,
                resolution.Status == PricingResolutionStatus.Invalid
                    ? UsageCostStatus.UnsupportedPricing
                    : UsageCostStatus.MissingPricing,
                "No authorized pricing snapshot matches the recorded request context.");
        }

        var snapshot = resolution.Snapshot;
        if (snapshot.Authorization is not (PricingAuthorization.ExecutionApproved or PricingAuthorization.EstimationOnly) ||
            snapshot.RegionEligibility != PricingRegionEligibility.Supported ||
            snapshot.BillingProfile != PricingBillingProfile.StandardTextTokens ||
            snapshot.Currency != "USD" || snapshot.Region != usage.PricingRegion ||
            snapshot.InputPricePerMillionTokens is null || snapshot.OutputPricePerMillionTokens is null)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.UnsupportedPricing,
                "The resolved snapshot does not authorize the supported estimation region, currency, or billing profile.",
                snapshot);
        }

        var cachedInputEvidenceAvailable = usage.MetadataEvidence?.CachedInput?.Status ==
            BillingEvidenceStatus.Available;
        var cachedTokens = cachedInputEvidenceAvailable ? usage.CachedInputTokens!.Value : 0;
        var cacheWriteTokens = usage.CacheWriteTokens ?? 0;
        if (cachedTokens > 0 && snapshot.CachedInputPricePerMillionTokens is null)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.UnsupportedPricing,
                "Cached-input pricing is unavailable for the recorded cached usage.", snapshot);
        }

        decimal? cacheWriteRate = null;
        if (cacheWriteTokens > 0)
        {
            if (retention != CacheWriteRetention.ThirtyMinutes)
            {
                return Unpriced(usage, calculatedAt, UsageCostStatus.UnauthorizedPricing,
                    "Only explicitly evidenced thirty-minute cache writes are authorized.", snapshot);
            }

            var cacheWritePrice = snapshot.FindCacheWritePrice(retention);
            if (cacheWritePrice.Status != CacheWritePriceStatus.Found || cacheWritePrice.PricePerMillionTokens is null)
            {
                return Unpriced(usage, calculatedAt, UsageCostStatus.UnsupportedPricing,
                    "Pricing for the verified cache-write retention is unavailable.", snapshot);
            }

            cacheWriteRate = cacheWritePrice.PricePerMillionTokens;
        }

        var assumptions = UsageCostEstimationAssumption.AdditionalBillingDimensionsUnresolved;
        var coverage = UsageCostEstimationCoverage.SupportedTokenCategories;
        if (!observedModelAvailable)
        {
            assumptions |= UsageCostEstimationAssumption.RequestedModelUsed;
        }

        if (!observedTierAvailable)
        {
            assumptions |= UsageCostEstimationAssumption.RequestedProcessingTierUsed;
        }

        if (!cachedInputEvidenceAvailable)
        {
            assumptions |= UsageCostEstimationAssumption.CachedInputPricedAtOrdinaryRate;
        }

        if (usage.CacheWriteTokens is null)
        {
            assumptions |= UsageCostEstimationAssumption.CacheWriteUsageUnavailable;
            coverage = UsageCostEstimationCoverage.LimitedTokenDerived;
        }

        if (usage.Status != UsageExecutionStatus.Completed)
        {
            assumptions |= UsageCostEstimationAssumption.RecordedUsageMayBeIncomplete;
            coverage = UsageCostEstimationCoverage.LimitedTokenDerived;
        }

        if (usage.IsStreaming && usage.MetadataEvidence?.StreamingTerminalStatus != BillingEvidenceStatus.Available)
        {
            assumptions |= UsageCostEstimationAssumption.StreamingTerminalBillingUnavailable;
            coverage = UsageCostEstimationCoverage.LimitedTokenDerived;
        }

        try
        {
            checked
            {
                var ordinaryTokens = inputTokens - cachedTokens - cacheWriteTokens;
                var ordinaryCost = ordinaryTokens * snapshot.InputPricePerMillionTokens.Value / TokensPerMillion;
                var cachedCost = cachedTokens == 0
                    ? 0m
                    : cachedTokens * snapshot.CachedInputPricePerMillionTokens!.Value / TokensPerMillion;
                decimal? cacheWriteCost = usage.CacheWriteTokens is null
                    ? null
                    : cacheWriteTokens == 0
                        ? 0m
                        : cacheWriteTokens * cacheWriteRate!.Value / TokensPerMillion;
                var outputCost = outputTokens * snapshot.OutputPricePerMillionTokens.Value / TokensPerMillion;
                var totalCost = ordinaryCost + cachedCost + (cacheWriteCost ?? 0m) + outputCost;
                var reason = BuildReason(assumptions, coverage);

                return CreateRecord(
                    usage,
                    calculatedAt,
                    UsageCostStatus.Estimated,
                    reason,
                    snapshot,
                    ordinaryCost,
                    cachedCost,
                    cacheWriteCost,
                    outputCost,
                    totalCost,
                    new UsageCostEstimationMetadata(pricingModel, assumptions, coverage));
            }
        }
        catch (OverflowException)
        {
            return Unpriced(usage, calculatedAt, UsageCostStatus.ArithmeticOverflow,
                "Estimated financial arithmetic exceeded the supported decimal range.", snapshot);
        }
    }

    private static bool TryValidateBillingEvidence(
        TokenUsageRecord usage,
        out UsageCostStatus status,
        out string reason)
    {
        status = UsageCostStatus.InvalidUsage;
        reason = "Recorded billing evidence is invalid or contradictory.";
        var evidence = usage.MetadataEvidence;
        if (evidence is null)
        {
            return true;
        }

        if (!Enum.IsDefined(evidence.MetadataStatus) || !Enum.IsDefined(evidence.StreamingTerminalStatus) ||
            !Enum.IsDefined(evidence.Source) ||
            evidence.MetadataStatus is BillingEvidenceStatus.Invalid or BillingEvidenceStatus.Inconsistent ||
            evidence.StreamingTerminalStatus is BillingEvidenceStatus.Invalid or BillingEvidenceStatus.Inconsistent)
        {
            return false;
        }

        var items = new (BillingTokenEvidence? Evidence, long? Recorded, bool OptionalDimension)[]
        {
            (evidence.Input, usage.InputTokens, false),
            (evidence.Output, usage.OutputTokens, false),
            (evidence.Total, usage.TotalTokens, false),
            (evidence.CachedInput, usage.CachedInputTokens, true),
            (evidence.CacheWrite, usage.CacheWriteTokens, true),
            (evidence.Reasoning, usage.ReasoningTokens, false)
        };

        if (evidence.MetadataStatus is BillingEvidenceStatus.Unsupported or BillingEvidenceStatus.Ambiguous ||
            evidence.StreamingTerminalStatus is BillingEvidenceStatus.Unsupported or BillingEvidenceStatus.Ambiguous)
        {
            status = UsageCostStatus.UnsupportedBillingEvidence;
            reason = "Billing metadata or streaming evidence is unsupported or ambiguous.";
            return false;
        }

        if (evidence.MetadataStatus == BillingEvidenceStatus.Available &&
            evidence.Source is BillingEvidenceSource.Unavailable or BillingEvidenceSource.VerifiedResponseHeader)
        {
            status = UsageCostStatus.UnsupportedBillingEvidence;
            reason = "Available billing metadata has an unsupported source.";
            return false;
        }

        if ((evidence.MetadataStatus is BillingEvidenceStatus.Missing or BillingEvidenceStatus.ExplicitNull or
                BillingEvidenceStatus.Unavailable) &&
            (items.Any(item => item.Evidence?.Status == BillingEvidenceStatus.Available) ||
             items.Any(item => item.Recorded.HasValue)))
        {
            status = UsageCostStatus.InvalidUsage;
            reason = "Available token evidence or recorded usage contradicts the unavailable metadata status.";
            return false;
        }

        foreach (var (item, recorded, optionalDimension) in items)
        {
            if (item is null)
            {
                continue;
            }

            if (!Enum.IsDefined(item.Status) || !Enum.IsDefined(item.Source) ||
                item.Status is BillingEvidenceStatus.Invalid or BillingEvidenceStatus.Inconsistent ||
                item.Value is < 0 ||
                (item.Status == BillingEvidenceStatus.Available && item.Value is null) ||
                (item.Status != BillingEvidenceStatus.Available && item.Value.HasValue) ||
                (item.Status == BillingEvidenceStatus.Available && item.Value != recorded) ||
                (item.Status != BillingEvidenceStatus.Available && recorded.HasValue))
            {
                return false;
            }

            if (item.Status == BillingEvidenceStatus.Available &&
                item.Source is BillingEvidenceSource.Unavailable or BillingEvidenceSource.VerifiedResponseHeader)
            {
                status = UsageCostStatus.UnsupportedBillingEvidence;
                reason = "Available token evidence has an unsupported source.";
                return false;
            }

            if (item.Status == BillingEvidenceStatus.Ambiguous ||
                (item.Status == BillingEvidenceStatus.Unsupported &&
                 !(optionalDimension && recorded is null)))
            {
                status = UsageCostStatus.UnsupportedBillingEvidence;
                reason = "A recorded billing dimension is explicitly unsupported or ambiguous.";
                return false;
            }
        }

        if (usage.IsStreaming && evidence.StreamCompletedSuccessfully.HasValue &&
            evidence.StreamCompletedSuccessfully.Value != (usage.Status == UsageExecutionStatus.Completed))
        {
            status = UsageCostStatus.InvalidUsage;
            reason = "Streaming completion evidence contradicts the recorded execution status.";
            return false;
        }

        if (evidence.ProviderUsageObserved != true && items.Any(item => item.Recorded.HasValue))
        {
            return false;
        }

        return true;
    }

    private static bool TryValidateRetentionEvidence(
        TokenUsageRecord usage,
        out CacheWriteRetention retention,
        out UsageCostStatus status,
        out string reason)
    {
        retention = default;
        status = UsageCostStatus.UnsupportedBillingEvidence;
        reason = "Cache-write retention evidence is unavailable or unsupported.";
        var evidence = usage.CacheWriteRetentionTokens;

        if (evidence.Keys.Any(key =>
                key is not (nameof(CacheWriteRetention.ThirtyMinutes) or nameof(CacheWriteRetention.TwelveHours))))
        {
            return false;
        }

        if (!FinancialUsageCostRecordValidator.HasValidRetentionEvidenceStates(evidence))
        {
            status = evidence.Values.Any(item => item.Value is < 0) ||
                     evidence.Values.Any(item => item.Status is BillingEvidenceStatus.Invalid or BillingEvidenceStatus.Inconsistent)
                ? UsageCostStatus.InvalidUsage
                : UsageCostStatus.UnsupportedBillingEvidence;
            reason = "Cache-write retention evidence has an invalid value, state, or source.";
            return false;
        }

        var cacheWriteTokens = usage.CacheWriteTokens;
        if (cacheWriteTokens is null)
        {
            if (evidence.Values.Any(item => item.Value is > 0))
            {
                status = UsageCostStatus.InvalidUsage;
                reason = "Retention-specific usage contradicts unavailable cache-write usage.";
                return false;
            }

            return true;
        }

        if (cacheWriteTokens == 0)
        {
            if (evidence.Values.Any(item => item.Value is > 0))
            {
                status = UsageCostStatus.InvalidUsage;
                reason = "Retention-specific usage exceeds the recorded zero cache-write count.";
                return false;
            }

            return true;
        }

        if (usage.MetadataEvidence?.CacheWrite is not { } cacheWriteEvidence ||
            cacheWriteEvidence.Status != BillingEvidenceStatus.Available ||
            cacheWriteEvidence.Value != cacheWriteTokens ||
            cacheWriteEvidence.Source != BillingEvidenceSource.VerifiedRawProviderResponse)
        {
            status = UsageCostStatus.UnsupportedBillingEvidence;
            reason = "Positive cache-write usage requires matching verified raw-provider evidence.";
            return false;
        }

        if (evidence.Count != 1)
        {
            return false;
        }

        var (key, value) = evidence.Single();
        if (key == nameof(CacheWriteRetention.TwelveHours))
        {
            status = UsageCostStatus.UnauthorizedPricing;
            reason = "Twelve-hour cache-write pricing is not authorized.";
            return false;
        }

        if (value.Status != BillingEvidenceStatus.Available || value.Value != cacheWriteTokens ||
            value.Source != BillingEvidenceSource.VerifiedRawProviderResponse)
        {
            return false;
        }

        retention = CacheWriteRetention.ThirtyMinutes;
        return true;
    }

    private static string BuildReason(
        UsageCostEstimationAssumption assumptions,
        UsageCostEstimationCoverage coverage)
    {
        var reasons = new List<string>
        {
            "This token-derived estimate is not an invoice charge, actual cost, or guaranteed upper bound."
        };

        if (assumptions.HasFlag(UsageCostEstimationAssumption.RequestedModelUsed))
        {
            reasons.Add("Requested model used because observed model was unavailable.");
        }

        if (assumptions.HasFlag(UsageCostEstimationAssumption.RequestedProcessingTierUsed))
        {
            reasons.Add("Requested processing tier used because observed tier was unavailable.");
        }

        if (assumptions.HasFlag(UsageCostEstimationAssumption.CachedInputPricedAtOrdinaryRate))
        {
            reasons.Add("Cached-input usage was unavailable and input was priced at the ordinary input rate.");
        }

        if (assumptions.HasFlag(UsageCostEstimationAssumption.CacheWriteUsageUnavailable))
        {
            reasons.Add("Cache-write usage and any associated charge remain unresolved.");
        }

        if (assumptions.HasFlag(UsageCostEstimationAssumption.RecordedUsageMayBeIncomplete))
        {
            reasons.Add("Execution did not complete normally; recorded usage may be incomplete.");
        }

        if (assumptions.HasFlag(UsageCostEstimationAssumption.StreamingTerminalBillingUnavailable))
        {
            reasons.Add("Terminal streaming billing evidence is unavailable.");
        }

        reasons.Add("Additional provider billing dimensions remain unresolved.");
        if (coverage == UsageCostEstimationCoverage.LimitedTokenDerived)
        {
            reasons.Add("Coverage is limited to the supported token-derived categories represented in the record.");
        }

        return string.Join(" ", reasons);
    }

    private static UsageCostRecord Unpriced(
        TokenUsageRecord usage,
        DateTimeOffset calculatedAt,
        UsageCostStatus status,
        string reason,
        ModelPricingSnapshot? snapshot = null) =>
        CreateRecord(usage, calculatedAt, status, reason, snapshot, null, null, null, null, null, null);

    private static UsageCostRecord CreateRecord(
        TokenUsageRecord usage,
        DateTimeOffset calculatedAt,
        UsageCostStatus status,
        string? reason,
        ModelPricingSnapshot? snapshot,
        decimal? inputCost,
        decimal? cachedInputCost,
        decimal? cacheWriteCost,
        decimal? outputCost,
        decimal? totalCost,
        UsageCostEstimationMetadata? estimationMetadata) =>
        new(
            usage.RequestId,
            usage.ExecutionId,
            usage.AssignmentId,
            usage.AgentName,
            usage.Provider,
            usage.ActualModel,
            snapshot?.PricingId,
            snapshot?.Currency ?? usage.Currency,
            inputCost,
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
            usage.MetadataEvidence)
        {
            CacheWriteRetentionTokens = usage.CacheWriteRetentionTokens,
            EstimationMetadata = estimationMetadata
        };
}
