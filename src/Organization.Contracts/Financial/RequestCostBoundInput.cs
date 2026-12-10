namespace Organization.Contracts.Financial;

public sealed record RequestCostBoundInput(
    Guid RequestId,
    string Provider,
    string Model,
    string RequestedProcessingTier,
    long? MaximumInputTokens,
    long? MaximumOutputTokens,
    int? MaximumAttempts,
    bool InputLimitVerified,
    bool OutputLimitVerified,
    bool AttemptLimitVerified,
    DateTimeOffset RequestedAt);