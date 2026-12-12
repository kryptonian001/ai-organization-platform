using Organization.Contracts.Financial;

namespace Agents.WebAPI.Configuration;

public interface IApprovedPricingScheduleValidator
{
    void Validate(IReadOnlyList<ModelPricingSnapshot> activeSnapshots);
}

public sealed class ApprovedPricingScheduleValidator : IApprovedPricingScheduleValidator
{
    public void Validate(IReadOnlyList<ModelPricingSnapshot> activeSnapshots)
    {
        ArgumentNullException.ThrowIfNull(activeSnapshots);

        var bands = activeSnapshots.OrderBy(snapshot => snapshot.MinimumInputTokens).ToArray();
        if (bands.Length != 2 ||
            !Matches(bands[0], 0, 272000, 0.10m, 0.01m, 0.125m, 0.50m) ||
            !Matches(bands[1], 272001, 922000, 0.20m, 0.02m, 0.25m, 0.75m))
        {
            throw new InvalidOperationException(
                "The active pricing schedule does not match the approved GPT-6 Luna Standard policy.");
        }
    }

    private static bool Matches(
        ModelPricingSnapshot snapshot, long minimum, long maximum,
        decimal input, decimal cached, decimal cacheWrite, decimal output) =>
        snapshot.Provider == "OpenAI" &&
        snapshot.Model == "gpt-6-luna" &&
        snapshot.ProcessingTier == ProcessingTiers.Standard &&
        snapshot.Region == "Global" &&
        snapshot.Currency == "USD" &&
        snapshot.BillingProfile == PricingBillingProfile.StandardTextTokens &&
        snapshot.Authorization == PricingAuthorization.ExecutionApproved &&
        snapshot.RegionEligibility == PricingRegionEligibility.Supported &&
        snapshot.MinimumInputTokens == minimum &&
        snapshot.MaximumInputTokens == maximum &&
        snapshot.MaximumSupportedInputTokens == 922000 &&
        snapshot.InputPricePerMillionTokens == input &&
        snapshot.CachedInputPricePerMillionTokens == cached &&
        snapshot.OutputPricePerMillionTokens == output &&
        snapshot.CacheWritePrices.Count == 1 &&
        snapshot.FindCacheWritePrice(CacheWriteRetention.ThirtyMinutes) is
            { Status: CacheWritePriceStatus.Found, PricePerMillionTokens: var price } &&
        price == cacheWrite;
}
