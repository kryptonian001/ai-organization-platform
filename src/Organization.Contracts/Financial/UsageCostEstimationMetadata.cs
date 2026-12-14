namespace Organization.Contracts.Financial;

[Flags]
public enum UsageCostEstimationAssumption
{
    None = 0,
    RequestedModelUsed = 1,
    RequestedProcessingTierUsed = 2,
    CachedInputPricedAtOrdinaryRate = 4,
    RecordedUsageMayBeIncomplete = 8,
    CacheWriteUsageUnavailable = 16,
    AdditionalBillingDimensionsUnresolved = 32,
    StreamingTerminalBillingUnavailable = 64
}

public enum UsageCostEstimationCoverage
{
    SupportedTokenCategories = 1,
    LimitedTokenDerived = 2,
    Unavailable = 3
}

public sealed record UsageCostEstimationMetadata(
    string PricingModel,
    UsageCostEstimationAssumption Assumptions,
    UsageCostEstimationCoverage Coverage);
