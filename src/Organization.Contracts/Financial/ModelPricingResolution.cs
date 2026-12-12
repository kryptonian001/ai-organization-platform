namespace Organization.Contracts.Financial;

public enum PricingPurpose
{
    Estimation = 1,
    Execution = 2
}

public enum PricingResolutionStatus
{
    Found,
    Missing,
    Invalid,
    Ambiguous,
    Unauthorized
}

/// <summary>All dimensions, including input context, must be known for resolution.</summary>
public sealed class ModelPricingQuery
{
    public ModelPricingQuery(string provider, string model, string processingTier, string region,
        string currency, long? inputTokens, DateTimeOffset effectiveAt, PricingPurpose purpose)
    {
        Provider = provider;
        Model = model;
        ProcessingTier = processingTier;
        Region = region;
        Currency = currency;
        InputTokens = inputTokens;
        EffectiveAt = effectiveAt;
        Purpose = purpose;
    }

    public string Provider { get; }
    public string Model { get; }
    public string ProcessingTier { get; }
    public string Region { get; }
    public string Currency { get; }
    public long? InputTokens { get; }
    public DateTimeOffset EffectiveAt { get; }
    public PricingPurpose Purpose { get; }
}

public sealed class ModelPricingResolution
{
    public ModelPricingResolution(PricingResolutionStatus status, ModelPricingSnapshot? snapshot = null,
        ModelPricing? legacyPricing = null)
    {
        Status = status;
        Snapshot = snapshot;
        LegacyPricing = legacyPricing;
    }

    public PricingResolutionStatus Status { get; }
    public ModelPricingSnapshot? Snapshot { get; }
    /// <summary>Legacy ID metadata only; it is not eligible for context-aware resolution.</summary>
    public ModelPricing? LegacyPricing { get; }
}
