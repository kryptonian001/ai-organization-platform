using System.Collections.ObjectModel;

namespace Organization.Contracts.Usage;

public enum BillingEvidenceStatus
{
    Available,
    Missing,
    ExplicitNull,
    Invalid,
    Inconsistent,
    Unsupported,
    Ambiguous,
    Unavailable
}

public enum BillingEvidenceSource
{
    NativeSdk,
    MicrosoftExtensionsAi,
    VerifiedRawProviderResponse,
    VerifiedResponseHeader,
    Unavailable
}

public sealed record BillingTokenEvidence(
    long? Value,
    BillingEvidenceStatus Status,
    BillingEvidenceSource Source);

public sealed record BillingMetadataEvidence(
    BillingTokenEvidence? Input,
    BillingTokenEvidence? Output,
    BillingTokenEvidence? Total,
    BillingTokenEvidence? CachedInput,
    BillingTokenEvidence? CacheWrite,
    BillingTokenEvidence? Reasoning,
    BillingEvidenceStatus MetadataStatus,
    BillingEvidenceStatus StreamingTerminalStatus,
    bool? StreamCompletedSuccessfully,
    bool? ProviderFinishObserved,
    bool? ProviderUsageObserved,
    BillingEvidenceSource Source)
{
    public static BillingMetadataEvidence Unknown(BillingEvidenceSource source = BillingEvidenceSource.Unavailable) =>
        new(null, null, null, null, null, null,
            BillingEvidenceStatus.Missing,
            BillingEvidenceStatus.Unavailable,
            null, null, null, source);
}

public sealed record TokenUsageRecord(
    Guid RequestId,
    Guid? ExecutionId,
    Guid? AssignmentId,
    string AgentName,
    string Provider,
    string RequestedModel,
    string? ActualModel,
    long? InputTokens,
    long? OutputTokens,
    long? TotalTokens,
    long? CachedInputTokens,
    DateTimeOffset StartedAt,
    DateTimeOffset CompletedAt,
    TimeSpan Duration,
    UsageExecutionStatus Status,
    string? ErrorType,
    bool IsStreaming,
    string? RequestedProcessingTier = null,
    string? ActualProcessingTier = null,
    string? ProviderRequestId = null,
    string? ProviderCompletionId = null,
    long? ReasoningTokens = null,
    long? CacheWriteTokens = null,
    BillingMetadataEvidence? MetadataEvidence = null,
    string? EmployeeIdentity = null,
    string? PricingRegion = null,
    string? Currency = null,
    string? OrganizationIdentity = null)
{
    public string EmployeeIdentity { get; init; } =
        EmployeeIdentity ?? AgentName;

    private IReadOnlyDictionary<string, BillingTokenEvidence> _cacheWriteRetentionTokens =
        new ReadOnlyDictionary<string, BillingTokenEvidence>(
            new Dictionary<string, BillingTokenEvidence>(StringComparer.Ordinal));

    public IReadOnlyDictionary<string, BillingTokenEvidence> CacheWriteRetentionTokens
    {
        get => _cacheWriteRetentionTokens;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _cacheWriteRetentionTokens = new ReadOnlyDictionary<string, BillingTokenEvidence>(
                new Dictionary<string, BillingTokenEvidence>(value, StringComparer.Ordinal));
        }
    }

    public bool HasUsageData =>
        InputTokens.HasValue ||
        OutputTokens.HasValue ||
        TotalTokens.HasValue ||
        CachedInputTokens.HasValue ||
        ReasoningTokens.HasValue ||
        CacheWriteTokens.HasValue;

    public bool HasCompleteTokenCounts =>
        InputTokens.HasValue &&
        OutputTokens.HasValue &&
        TotalTokens.HasValue;
}