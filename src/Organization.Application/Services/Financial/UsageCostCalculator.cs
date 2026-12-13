using Organization.Application.Interfaces.Financial;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;

namespace Organization.Application.Services.Financial;

public sealed class UsageCostCalculator(
    IModelPricingCatalog pricingCatalog)
    : IUsageCostCalculator
{
    private const decimal TokensPerMillion = 1_000_000m;

    public UsageCostRecord Calculate(
        TokenUsageRecord usage)
    {
        ArgumentNullException.ThrowIfNull(usage);

        var actualModelKnown =
            !string.IsNullOrWhiteSpace(usage.ActualModel);

        var model = actualModelKnown
            ? usage.ActualModel!
            : usage.RequestedModel;

        if (string.IsNullOrWhiteSpace(model) ||
            string.IsNullOrWhiteSpace(usage.Provider))
        {
            return CreateUnpricedRecord(
                usage,
                model,
                UsageCostStatus.InvalidUsage,
                "Provider or model is missing.");
        }

        if (usage.InputTokens is < 0 ||
            usage.OutputTokens is < 0 ||
            usage.TotalTokens is < 0 ||
            usage.CachedInputTokens is < 0)
        {
            return CreateUnpricedRecord(
                usage,
                model,
                UsageCostStatus.InvalidUsage,
                "Token counts cannot be negative.");
        }

        if (usage.InputTokens is null ||
            usage.OutputTokens is null)
        {
            return CreateUnpricedRecord(
                usage,
                model,
                UsageCostStatus.IncompleteUsage,
                "Input or output token counts are unknown.");
        }

        var inputTokens = usage.InputTokens.Value;
        var outputTokens = usage.OutputTokens.Value;

        if (usage.CachedInputTokens > inputTokens)
        {
            return CreateUnpricedRecord(
                usage,
                model,
                UsageCostStatus.InvalidUsage,
                "Cached input exceeds total input.");
        }

        if (usage.TotalTokens is long totalTokens &&
            (decimal)inputTokens + outputTokens
                != totalTokens)
        {
            return CreateUnpricedRecord(
                usage,
                model,
                UsageCostStatus.InvalidUsage,
                "Reported total does not equal input " +
                "plus output tokens.");
        }

        var actualTierKnown =
            !string.IsNullOrWhiteSpace(
                usage.ActualProcessingTier);

        var processingTier = actualTierKnown
            ? usage.ActualProcessingTier
            : usage.RequestedProcessingTier;

        if (string.IsNullOrWhiteSpace(processingTier))
        {
            return CreateUnpricedRecord(
                usage,
                model,
                UsageCostStatus.IncompleteUsage,
                "Processing tier is unknown.");
        }

        if (!ProcessingTiers.IsSupported(processingTier))
        {
            return CreateUnpricedRecord(
                usage,
                model,
                UsageCostStatus.UnsupportedPricing,
                "The reported processing tier is unsupported.");
        }

        var pricing = pricingCatalog.Find(
            usage.Provider,
            model,
            processingTier,
            usage.StartedAt);

        if (pricing is null)
        {
            return CreateUnpricedRecord(
                usage,
                model,
                UsageCostStatus.MissingPricing,
                "No applicable model pricing was found.");
        }

        if (pricing.MaximumSupportedInputTokens is { } maximum
            && inputTokens > maximum)
        {
            return CreateUnpricedRecord(
                usage,
                model,
                UsageCostStatus.UnsupportedPricing,
                "Input tokens exceed the supported pricing range.",
                pricing);
        }

        if (pricing.BillingProfile != "StandardTextTokens")
        {
            return CreateUnpricedRecord(
                usage,
                model,
                UsageCostStatus.UnsupportedPricing,
                "The pricing billing profile is unsupported.",
                pricing);
        }

        if (!string.Equals(
                pricing.Currency,
                "USD",
                StringComparison.OrdinalIgnoreCase))
        {
            return CreateUnpricedRecord(
                usage,
                model,
                UsageCostStatus.UnsupportedPricing,
                "Only USD pricing is supported.",
                pricing);
        }

        var cachedTokens = usage.CachedInputTokens ?? 0;

        if (cachedTokens > 0 &&
            pricing.CachedInputPricePerMillionTokens is null)
        {
            return CreateUnpricedRecord(
                usage,
                model,
                UsageCostStatus.UnsupportedPricing,
                "Cached input pricing is unavailable.",
                pricing);
        }

        var uncachedTokens =
            inputTokens - cachedTokens;

        var inputCost =
            uncachedTokens / TokensPerMillion
            * pricing.InputPricePerMillionTokens;

        var cachedCost =
            cachedTokens / TokensPerMillion
            * (pricing.CachedInputPricePerMillionTokens ?? 0m);

        var outputCost =
            outputTokens / TokensPerMillion
            * pricing.OutputPricePerMillionTokens;

        var totalCost =
            inputCost + cachedCost + outputCost;

        var reasons = new List<string>
        {
            "Legacy context-free token pricing is an estimate, not evidence-qualified actual cost."
        };

        if (!actualTierKnown)
        {
            reasons.Add(
                "Requested processing tier used because the " +
                "actual tier was not reported.");
        }

        if (actualTierKnown
            && !string.IsNullOrWhiteSpace(
                usage.RequestedProcessingTier)
            && !string.Equals(
                usage.RequestedProcessingTier,
                usage.ActualProcessingTier,
                StringComparison.Ordinal))
        {
            reasons.Add(
                "Actual processing tier differs from the " +
                "requested processing tier.");
        }

        if (pricing.RequiresAdditionalBillingReconciliation)
        {
            reasons.Add(
                "Additional provider billing dimensions may apply; " +
                "this amount is a token-derived estimate.");
        }

        if (!actualModelKnown)
        {
            reasons.Add(
                "Requested model used because actual " +
                "model was not reported.");
        }

        if (usage.CachedInputTokens is null &&
            inputTokens > 0)
        {
            reasons.Add(
                "Cached input count unknown; all input " +
                "priced at standard rate.");
        }

        if (usage.Status != UsageExecutionStatus.Completed)
        {
            reasons.Add(
                "Request did not complete normally; " +
                "reported usage may be incomplete.");
        }

        const UsageCostStatus status = UsageCostStatus.Estimated;

        return new UsageCostRecord(
            RequestId: usage.RequestId,
            ExecutionId: usage.ExecutionId,
            AssignmentId: usage.AssignmentId,
            AgentName: usage.AgentName,
            Provider: usage.Provider,
            Model: model,
            PricingId: pricing.PricingId,
            Currency: "USD",
            InputCost: inputCost,
            CachedInputCost: cachedCost,
            OutputCost: outputCost,
            TotalCost: totalCost,
            Status: status,
            Reason: string.Join(" ", reasons),
            CalculatedAt: DateTimeOffset.UtcNow,
            RequestedProcessingTier: usage.RequestedProcessingTier,
            ActualProcessingTier: usage.ActualProcessingTier,
            PricingProcessingTier: pricing.ProcessingTier);
    }

    private static UsageCostRecord CreateUnpricedRecord(
        TokenUsageRecord usage,
        string model,
        UsageCostStatus status,
        string reason,
        ModelPricing? pricing = null)
    {
        return new UsageCostRecord(
            RequestId: usage.RequestId,
            ExecutionId: usage.ExecutionId,
            AssignmentId: usage.AssignmentId,
            AgentName: usage.AgentName,
            Provider: usage.Provider,
            Model: model,
            PricingId: pricing?.PricingId,
            Currency: pricing?.Currency,
            InputCost: null,
            CachedInputCost: null,
            OutputCost: null,
            TotalCost: null,
            Status: status,
            Reason: reason,
            CalculatedAt: DateTimeOffset.UtcNow,
            RequestedProcessingTier: usage.RequestedProcessingTier,
            ActualProcessingTier: usage.ActualProcessingTier,
            PricingProcessingTier: pricing?.ProcessingTier);
    }
}