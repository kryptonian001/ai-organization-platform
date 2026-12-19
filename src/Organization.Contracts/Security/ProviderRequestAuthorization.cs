namespace Organization.Contracts.Security;

public sealed record ProviderRequestAuthorization(
    Guid RequestId,
    Guid? ExecutionId,
    Guid? AssignmentId,
    string AgentName,
    string Provider,
    string Model,
    string ProcessingTier,
    int MaximumOutputTokens,
    bool IsStreaming,
    DateTimeOffset IssuedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset RequestOccurredAtUtc);