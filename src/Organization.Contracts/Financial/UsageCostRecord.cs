namespace Organization.Contracts.Financial;

public sealed record UsageCostRecord(
    Guid RequestId,
    Guid? ExecutionId,
    Guid? AssignmentId,
    string AgentName,
    string Provider,
    string Model,
    Guid? PricingId,
    string? Currency,
    decimal? InputCost,
    decimal? CachedInputCost,
    decimal? OutputCost,
    decimal? TotalCost,
    UsageCostStatus Status,
    string? Reason,
    DateTimeOffset CalculatedAt,
    string? RequestedProcessingTier = null,
    string? ActualProcessingTier = null,
    string? PricingProcessingTier = null);