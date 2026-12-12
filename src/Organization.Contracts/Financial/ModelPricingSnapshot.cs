using System.Collections.ObjectModel;

namespace Organization.Contracts.Financial;

public enum PricingAuthorization
{
    ResearchOnly = 1,
    NotAuthorized = 2,
    EstimationOnly = 3,
    ExecutionApproved = 4
}

public enum PricingRegionEligibility
{
    Unsupported = 1,
    Supported = 2
}

public enum PricingBillingProfile
{
    /// <summary>Input and output rates must be positive; optional cache rates may be zero.</summary>
    StandardTextTokens = 1
}

public enum CacheWriteRetention
{
    ThirtyMinutes = 1,
    TwelveHours = 2
}

public enum CacheWritePriceStatus
{
    Found,
    Missing,
    Unsupported
}

public sealed class CacheWritePriceResult
{
    public CacheWritePriceResult(CacheWritePriceStatus status, decimal? pricePerMillionTokens = null)
    {
        Status = status;
        PricePerMillionTokens = pricePerMillionTokens;
    }

    public CacheWritePriceStatus Status { get; }
    public decimal? PricePerMillionTokens { get; }
}

/// <summary>
/// A single pricing band with its own identity. Time is [from, until); context bounds
/// and the model maximum are inclusive. Null maximum means long.MaxValue.
/// Region support is an explicit catalog-author attestation, not provider discovery.
/// </summary>
public sealed class ModelPricingSnapshot
{
    public ModelPricingSnapshot(
        Guid pricingId, string provider, string model, string processingTier, string region, string currency,
        DateTimeOffset effectiveFrom, DateTimeOffset? effectiveUntil, DateTimeOffset? providerEffectiveFrom,
        long minimumInputTokens, long? maximumInputTokens, long? maximumSupportedInputTokens,
        decimal? inputPricePerMillionTokens, decimal? cachedInputPricePerMillionTokens,
        decimal? outputPricePerMillionTokens, IEnumerable<KeyValuePair<CacheWriteRetention, decimal?>> cacheWritePrices,
        PricingBillingProfile billingProfile, PricingRegionEligibility regionEligibility,
        PricingAuthorization authorization, string sourceReference, DateTimeOffset? verifiedAt,
        string? approvedBy, DateTimeOffset? approvedAt, string? approvalReference)
    {
        ArgumentNullException.ThrowIfNull(cacheWritePrices);
        PricingId = pricingId;
        Provider = provider;
        Model = model;
        ProcessingTier = processingTier;
        Region = region;
        Currency = currency;
        EffectiveFrom = effectiveFrom;
        EffectiveUntil = effectiveUntil;
        ProviderEffectiveFrom = providerEffectiveFrom;
        MinimumInputTokens = minimumInputTokens;
        MaximumInputTokens = maximumInputTokens;
        MaximumSupportedInputTokens = maximumSupportedInputTokens;
        InputPricePerMillionTokens = inputPricePerMillionTokens;
        CachedInputPricePerMillionTokens = cachedInputPricePerMillionTokens;
        OutputPricePerMillionTokens = outputPricePerMillionTokens;
        CacheWritePrices = new ReadOnlyDictionary<CacheWriteRetention, decimal?>(
            cacheWritePrices.ToDictionary(x => x.Key, x => x.Value));
        BillingProfile = billingProfile;
        RegionEligibility = regionEligibility;
        Authorization = authorization;
        SourceReference = sourceReference;
        VerifiedAt = verifiedAt;
        ApprovedBy = approvedBy;
        ApprovedAt = approvedAt;
        ApprovalReference = approvalReference;
    }

    public Guid PricingId { get; }
    public string Provider { get; }
    public string Model { get; }
    public string ProcessingTier { get; }
    public string Region { get; }
    public string Currency { get; }
    public DateTimeOffset EffectiveFrom { get; }
    public DateTimeOffset? EffectiveUntil { get; }
    public DateTimeOffset? ProviderEffectiveFrom { get; }
    public long MinimumInputTokens { get; }
    public long? MaximumInputTokens { get; }
    public long? MaximumSupportedInputTokens { get; }
    public decimal? InputPricePerMillionTokens { get; }
    public decimal? CachedInputPricePerMillionTokens { get; }
    public decimal? OutputPricePerMillionTokens { get; }
    public IReadOnlyDictionary<CacheWriteRetention, decimal?> CacheWritePrices { get; }
    public PricingBillingProfile BillingProfile { get; }
    public PricingRegionEligibility RegionEligibility { get; }
    public PricingAuthorization Authorization { get; }
    public string SourceReference { get; }
    public DateTimeOffset? VerifiedAt { get; }
    public string? ApprovedBy { get; }
    public DateTimeOffset? ApprovedAt { get; }
    public string? ApprovalReference { get; }

    public CacheWritePriceResult FindCacheWritePrice(CacheWriteRetention retention)
    {
        if (retention != CacheWriteRetention.ThirtyMinutes)
            return new(CacheWritePriceStatus.Unsupported);

        return CacheWritePrices.TryGetValue(retention, out var price) && price.HasValue
            ? new(CacheWritePriceStatus.Found, price)
            : new(CacheWritePriceStatus.Missing);
    }
}
