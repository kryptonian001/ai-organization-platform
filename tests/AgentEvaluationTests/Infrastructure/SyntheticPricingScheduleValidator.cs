using Agents.WebAPI.Configuration;
using Organization.Contracts.Financial;

namespace AgentEvaluationTests.Infrastructure;

internal sealed class SyntheticPricingScheduleValidator
    : IApprovedPricingScheduleValidator
{
    private readonly string _expectedModel;

    public SyntheticPricingScheduleValidator(string expectedModel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedModel);

        _expectedModel = expectedModel;
    }

    public void Validate(
        IReadOnlyList<ModelPricingSnapshot> activeSnapshots)
    {
        ArgumentNullException.ThrowIfNull(activeSnapshots);

        if (activeSnapshots.Count != 1)
        {
            throw new InvalidOperationException(
                "Exactly one synthetic pricing band is required.");
        }

        var snapshot = activeSnapshots[0];

        if (!MatchesApprovedSyntheticSchedule(snapshot))
        {
            throw new InvalidOperationException(
                "The active pricing schedule does not match " +
                "the approved synthetic pricing policy.");
        }
    }

    private bool MatchesApprovedSyntheticSchedule(
        ModelPricingSnapshot snapshot)
    {
        var cacheWrite = snapshot.FindCacheWritePrice(
            CacheWriteRetention.ThirtyMinutes);

        return
            snapshot.Provider == "OpenAI" &&
            snapshot.Model == _expectedModel &&
            snapshot.ProcessingTier == ProcessingTiers.Standard &&
            snapshot.Region == "Global" &&
            snapshot.Currency == "USD" &&
            snapshot.BillingProfile ==
                PricingBillingProfile.StandardTextTokens &&
            snapshot.Authorization ==
                PricingAuthorization.ExecutionApproved &&
            snapshot.RegionEligibility ==
                PricingRegionEligibility.Supported &&
            snapshot.MinimumInputTokens == 0 &&
            snapshot.MaximumInputTokens == 272000 &&
            snapshot.MaximumSupportedInputTokens == 272000 &&
            snapshot.InputPricePerMillionTokens == 2.50m &&
            snapshot.CachedInputPricePerMillionTokens == 0.50m &&
            snapshot.OutputPricePerMillionTokens == 10.00m &&
            snapshot.CacheWritePrices.Count == 1 &&
            cacheWrite.Status == CacheWritePriceStatus.Found &&
            cacheWrite.PricePerMillionTokens == 1.25m;
    }
}