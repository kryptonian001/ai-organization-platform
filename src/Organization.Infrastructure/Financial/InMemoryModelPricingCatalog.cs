using Organization.Application.Interfaces.Financial;
using Organization.Contracts.Financial;

namespace Organization.Infrastructure.Financial;

public sealed class InMemoryModelPricingCatalog
    : IModelPricingCatalog
{
    private readonly ModelPricing[] _prices;

    public InMemoryModelPricingCatalog(
        IEnumerable<ModelPricing> prices)
    {
        ArgumentNullException.ThrowIfNull(prices);

        _prices = prices.ToArray();

        foreach (var price in _prices)
        {
            Validate(price);
        }

        if (_prices
            .GroupBy(x => x.PricingId)
            .Any(group => group.Count() > 1))
        {
            throw new ArgumentException(
                "Duplicate pricing identifiers.");
        }

        if (_prices
            .GroupBy(x => (
                Provider: x.Provider.ToUpperInvariant(),
                x.Model,
                x.ProcessingTier,
                x.EffectiveFrom))
            .Any(group => group.Count() > 1))
        {
            throw new ArgumentException(
                "Duplicate effective pricing definitions.");
        }
    }

    public ModelPricing? Find(
        string provider,
        string model,
        string processingTier,
        DateTimeOffset effectiveAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(processingTier);

        return _prices
            .Where(price =>
                string.Equals(
                    price.Provider,
                    provider,
                    StringComparison.OrdinalIgnoreCase)
                &&
                string.Equals(
                    price.Model,
                    model,
                    StringComparison.Ordinal)
                &&
                string.Equals(
                    price.ProcessingTier,
                    processingTier,
                    StringComparison.Ordinal)
                &&
                price.EffectiveFrom <= effectiveAt)
            .OrderByDescending(price => price.EffectiveFrom)
            .FirstOrDefault();
    }

    private static void Validate(ModelPricing price)
    {
        ArgumentNullException.ThrowIfNull(price);

        if (price.PricingId == Guid.Empty)
        {
            throw new ArgumentException(
                "PricingId is required.");
        }

        if (price.BillingProfile != "StandardTextTokens")
        {
            throw new ArgumentException(
                "Unsupported billing profile.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(
            price.Provider);

        ArgumentException.ThrowIfNullOrWhiteSpace(
            price.Model);

        ArgumentException.ThrowIfNullOrWhiteSpace(
            price.Currency);

        ArgumentException.ThrowIfNullOrWhiteSpace(
            price.SourceReference);

        if (price.InputPricePerMillionTokens < 0 ||
            price.OutputPricePerMillionTokens < 0 ||
            price.CachedInputPricePerMillionTokens is < 0)
        {
            throw new ArgumentException(
                "Pricing rates cannot be negative.");
        }

        if (price.CachedInputPricePerMillionTokens
            > price.InputPricePerMillionTokens)
        {
            throw new ArgumentException(
                "Cached input pricing cannot exceed " +
                "standard input pricing in this catalog.");
        }

        if (!ProcessingTiers.IsSupported(price.ProcessingTier))
        {
            throw new ArgumentException(
                "Unsupported or missing processing tier.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(
            price.ApprovedBy);

        ArgumentException.ThrowIfNullOrWhiteSpace(
            price.ApprovalReference);

        if (price.VerifiedAt is null ||
            price.ApprovedAt is null)
        {
            throw new ArgumentException(
                "Pricing verification and approval dates are required.");
        }

        if (price.ApprovedAt.Value < price.VerifiedAt.Value)
        {
            throw new ArgumentException(
                "Pricing cannot be approved before verification.");
        }

        if (price.EffectiveFrom < price.ApprovedAt.Value)
        {
            throw new ArgumentException(
                "Pricing cannot become effective before approval.");
        }

        if (price.ProviderEffectiveFrom is { } providerEffective &&
            providerEffective > price.EffectiveFrom)
        {
            throw new ArgumentException(
                "Organization pricing cannot precede provider pricing.");
        }

        if (price.MaximumSupportedInputTokens is <= 0)
        {
            throw new ArgumentException(
                "Maximum supported input tokens must be positive.");
        }
    }
}