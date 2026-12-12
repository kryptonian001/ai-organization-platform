using Organization.Contracts.Financial;

namespace Organization.Application.Interfaces.Financial;

public interface IModelPricingCatalog
{
    /// <summary>
    /// Legacy compatibility only: provider matching ignores case and the latest effective entry
    /// wins indefinitely. Legacy entries lack region, context and end dates, so this method
    /// cannot safely implement snapshot resolution. This semantic conflict remains unresolved.
    /// </summary>
    ModelPricing? Find(
        string provider,
        string model,
        string processingTier,
        DateTimeOffset effectiveAt);

    /// <summary>Resolves an exact, case-sensitive snapshot and context band, failing closed.</summary>
    ModelPricingResolution Resolve(ModelPricingQuery? query);

    /// <summary>Looks up snapshot or legacy metadata by ID; this is not execution authorization.</summary>
    ModelPricingResolution FindSnapshot(Guid pricingId);
}