namespace Organization.Contracts.Usage;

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
    string? ActualProcessingTier = null)
{
    public bool HasUsageData =>
        InputTokens.HasValue ||
        OutputTokens.HasValue ||
        TotalTokens.HasValue ||
        CachedInputTokens.HasValue;

    public bool HasCompleteTokenCounts =>
        InputTokens.HasValue &&
        OutputTokens.HasValue &&
        TotalTokens.HasValue;
}