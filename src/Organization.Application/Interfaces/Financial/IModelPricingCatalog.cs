using Organization.Contracts.Financial;

namespace Organization.Application.Interfaces.Financial;

public interface IModelPricingCatalog
{
    ModelPricing? Find(
        string provider,
        string model,
        string processingTier,
        DateTimeOffset effectiveAt);
}