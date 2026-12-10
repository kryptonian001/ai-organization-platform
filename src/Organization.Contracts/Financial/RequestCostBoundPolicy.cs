namespace Organization.Contracts.Financial;

public sealed record RequestCostBoundPolicy(
    Guid PolicyId,
    string Provider,
    string Model,
    string RequestedProcessingTier,
    string Currency,
    long MaximumSupportedInputTokens,
    long MaximumSupportedOutputTokens,
    decimal MaximumInputPricePerMillionTokens,
    decimal MaximumOutputPricePerMillionTokens,
    decimal MaximumAdditionalCostPerAttempt,
    int MaximumSupportedAttempts,
    bool BillingCoverageVerified,
    DateTimeOffset EffectiveFrom,
    DateTimeOffset ExpiresAt,
    string ApprovalReference);