using Organization.Contracts.Financial;
using Organization.Contracts.Usage;

namespace AgentEvaluationTests.Financial;

internal static class FinancialTestData
{
    public static readonly DateTimeOffset EffectiveDate =
        new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static ModelPricing CreatePricing(
        string provider = "Mock",
        string model = "test-model",
        decimal inputRate = 2.50m,
        decimal? cachedRate = 0.50m,
        decimal outputRate = 10.00m,
        DateTimeOffset? effectiveFrom = null,
        string processingTier = ProcessingTiers.Standard,
        long? maximumInputTokens = null,
        bool requiresReconciliation = false)
    {
        var effective = effectiveFrom ?? EffectiveDate;

        return new ModelPricing(
            PricingId: Guid.NewGuid(),
            Provider: provider,
            Model: model,
            Currency: "USD",
            InputPricePerMillionTokens: inputRate,
            CachedInputPricePerMillionTokens: cachedRate,
            OutputPricePerMillionTokens: outputRate,
            EffectiveFrom: effective,
            SourceReference: "Synthetic test pricing",
            VerifiedAt: effective.AddDays(-2),
            ProcessingTier: processingTier,
            ApprovedBy: "SyntheticTestApprover",
            ApprovedAt: effective.AddDays(-1),
            ApprovalReference: "SYNTHETIC-TEST-APPROVAL",
            MaximumSupportedInputTokens: maximumInputTokens,
            RequiresAdditionalBillingReconciliation: requiresReconciliation);
    }

    public static TokenUsageRecord CreateUsage(
        long? input = 1000,
        long? output = 500,
        long? total = 1500,
        long? cached = 200,
        string? actualModel = "test-model",
        string requestedModel = "test-model",
        string? requestedTier = ProcessingTiers.Standard,
        string? actualTier = ProcessingTiers.Standard)
    {
        var startedAt = EffectiveDate.AddDays(1);

        return new TokenUsageRecord(
            RequestId: Guid.NewGuid(),
            ExecutionId: Guid.NewGuid(),
            AssignmentId: Guid.NewGuid(),
            AgentName: "CTO",
            Provider: "Mock",
            RequestedModel: requestedModel,
            ActualModel: actualModel,
            InputTokens: input,
            OutputTokens: output,
            TotalTokens: total,
            CachedInputTokens: cached,
            StartedAt: startedAt,
            CompletedAt: startedAt.AddSeconds(1),
            Duration: TimeSpan.FromSeconds(1),
            Status: UsageExecutionStatus.Completed,
            ErrorType: null,
            IsStreaming: false,
            RequestedProcessingTier: requestedTier,
            ActualProcessingTier: actualTier);
    }
}