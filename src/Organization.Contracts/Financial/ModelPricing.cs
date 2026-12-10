namespace Organization.Contracts.Financial;

public sealed record ModelPricing(
    Guid PricingId,
    string Provider,
    string Model,
    string Currency,
    decimal InputPricePerMillionTokens,
    decimal? CachedInputPricePerMillionTokens,
    decimal OutputPricePerMillionTokens,
    DateTimeOffset EffectiveFrom,
    string SourceReference,
    DateTimeOffset? VerifiedAt = null,
    string BillingProfile = "StandardTextTokens",
    string? ProcessingTier = null,
    DateTimeOffset? ProviderEffectiveFrom = null,
    string? ApprovedBy = null,
    DateTimeOffset? ApprovedAt = null,
    string? ApprovalReference = null,
    long? MaximumSupportedInputTokens = null,
    bool RequiresAdditionalBillingReconciliation = false);