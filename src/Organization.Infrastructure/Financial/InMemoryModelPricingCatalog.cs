using Organization.Application.Interfaces.Financial;
using Organization.Contracts.Financial;

namespace Organization.Infrastructure.Financial;

public sealed class InMemoryModelPricingCatalog
    : IModelPricingCatalog
{
    private sealed record Entry(ModelPricing? Legacy, ModelPricingSnapshot? Snapshot);
    private readonly Entry[] _entries;

    public InMemoryModelPricingCatalog(
        IEnumerable<ModelPricing> prices)
        : this(prices, Array.Empty<ModelPricingSnapshot>())
    {
    }

    public InMemoryModelPricingCatalog(
        IEnumerable<ModelPricing> prices,
        IEnumerable<ModelPricingSnapshot> snapshots)
    {
        ArgumentNullException.ThrowIfNull(prices);
        ArgumentNullException.ThrowIfNull(snapshots);

        var legacyPrices = prices.ToArray();
        var snapshotPrices = snapshots.ToArray();

        foreach (var price in legacyPrices)
        {
            Validate(price);
        }

        if (legacyPrices
            .GroupBy(x => x.PricingId)
            .Any(group => group.Count() > 1))
        {
            throw new ArgumentException(
                "Duplicate pricing identifiers.");
        }

        if (legacyPrices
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

        foreach (var snapshot in snapshotPrices)
        {
            ValidateSnapshot(snapshot);
        }

        if (legacyPrices.Select(x => x.PricingId)
            .Concat(snapshotPrices.Select(x => x.PricingId))
            .GroupBy(id => id).Any(group => group.Count() > 1))
        {
            throw new ArgumentException("Duplicate pricing identifiers.");
        }

        ValidateLegacyCompatibility(legacyPrices, snapshotPrices);

        _entries = legacyPrices.Select(x => new Entry(x, null))
            .Concat(snapshotPrices.Select(x => new Entry(null, x))).ToArray();

        foreach (var group in snapshotPrices.GroupBy(x =>
            (x.Provider, x.Model, x.ProcessingTier, x.Region, x.Currency)))
        {
            var entries = group.ToArray();
            var boundaries = entries.Select(x => x.EffectiveFrom)
                .Concat(entries.Where(x => x.EffectiveUntil.HasValue).Select(x => x.EffectiveUntil!.Value))
                .Distinct().OrderBy(x => x);
            foreach (var at in boundaries)
            {
                var active = entries.Where(x => x.EffectiveFrom <= at &&
                    (x.EffectiveUntil is null || at < x.EffectiveUntil))
                    .OrderBy(x => x.MinimumInputTokens).ToArray();
                if (active.Length == 0)
                    continue;

                var modelMaximum = active[0].MaximumSupportedInputTokens ?? long.MaxValue;
                long expected = 0;
                for (var i = 0; i < active.Length; i++)
                {
                    var band = active[i];
                    var maximum = band.MaximumInputTokens ?? long.MaxValue;
                    if ((band.MaximumSupportedInputTokens ?? long.MaxValue) != modelMaximum ||
                        band.MinimumInputTokens != expected || maximum > modelMaximum ||
                        (i < active.Length - 1 && maximum == long.MaxValue))
                        throw new ArgumentException("Overlapping, inconsistent or non-contiguous pricing bands.");

                    if (i == active.Length - 1)
                    {
                        if (maximum != modelMaximum)
                            throw new ArgumentException("Pricing bands do not cover the model context maximum.");
                    }
                    else
                    {
                        expected = maximum + 1;
                    }
                }
            }
        }
    }

    private static void ValidateLegacyCompatibility(
        ModelPricing[] legacyPrices, ModelPricingSnapshot[] snapshots)
    {
        foreach (var legacy in legacyPrices)
        {
            var next = legacyPrices
                .Where(other =>
                    string.Equals(other.Provider, legacy.Provider, StringComparison.OrdinalIgnoreCase) &&
                    other.Model == legacy.Model &&
                    other.ProcessingTier == legacy.ProcessingTier &&
                    other.EffectiveFrom > legacy.EffectiveFrom)
                .Select(other => (DateTimeOffset?)other.EffectiveFrom)
                .Min();

            foreach (var snapshot in snapshots.Where(snapshot =>
                string.Equals(snapshot.Provider, legacy.Provider, StringComparison.OrdinalIgnoreCase) &&
                snapshot.Model == legacy.Model &&
                snapshot.ProcessingTier == legacy.ProcessingTier &&
                snapshot.Region == "Global" &&
                snapshot.MinimumInputTokens <= (legacy.MaximumSupportedInputTokens ?? long.MaxValue) &&
                (next is null || snapshot.EffectiveFrom < next) &&
                (snapshot.EffectiveUntil is null || legacy.EffectiveFrom < snapshot.EffectiveUntil)))
            {
                if (!string.Equals(legacy.Currency, snapshot.Currency, StringComparison.OrdinalIgnoreCase) ||
                    legacy.InputPricePerMillionTokens != snapshot.InputPricePerMillionTokens ||
                    legacy.CachedInputPricePerMillionTokens != snapshot.CachedInputPricePerMillionTokens ||
                    legacy.OutputPricePerMillionTokens != snapshot.OutputPricePerMillionTokens)
                {
                    throw new ArgumentException(
                        "Legacy and context-aware pricing conflict for overlapping dimensions and effective times.");
                }
            }
        }
    }

    public ModelPricingResolution FindSnapshot(Guid pricingId)
    {
        if (pricingId == Guid.Empty)
            return new(PricingResolutionStatus.Invalid);

        var matches = _entries.Where(x => (x.Snapshot?.PricingId ?? x.Legacy!.PricingId) == pricingId).Take(2).ToArray();
        return matches.Length switch
        {
            0 => new(PricingResolutionStatus.Missing),
            1 => new(PricingResolutionStatus.Found, matches[0].Snapshot, matches[0].Legacy),
            _ => new(PricingResolutionStatus.Ambiguous)
        };
    }

    public ModelPricingResolution Resolve(ModelPricingQuery? query)
    {
        if (query is null ||
            string.IsNullOrWhiteSpace(query.Provider) ||
            string.IsNullOrWhiteSpace(query.Model) ||
            !ProcessingTiers.IsSupported(query.ProcessingTier) ||
            string.IsNullOrWhiteSpace(query.Region) ||
            query.Currency != "USD" ||
            query.InputTokens is null or < 0 ||
            query.EffectiveAt == default ||
            query.Purpose is not (PricingPurpose.Estimation or PricingPurpose.Execution))
            return new(PricingResolutionStatus.Invalid);

        var matches = _entries.Where(x => x.Snapshot is not null).Select(x => x.Snapshot!).Where(x =>
            x.Provider == query.Provider &&
            x.Model == query.Model &&
            x.ProcessingTier == query.ProcessingTier &&
            x.Region == query.Region &&
            x.Currency == query.Currency &&
            x.EffectiveFrom <= query.EffectiveAt &&
            (x.EffectiveUntil is null || query.EffectiveAt < x.EffectiveUntil) &&
            x.MinimumInputTokens <= query.InputTokens &&
            query.InputTokens <= (x.MaximumInputTokens ?? long.MaxValue))
            .Take(2).ToArray();

        if (matches.Length == 0)
            return new(PricingResolutionStatus.Missing);
        if (matches.Length > 1)
            return new(PricingResolutionStatus.Ambiguous);

        var snapshot = matches[0];
        if (snapshot.Authorization is PricingAuthorization.ResearchOnly or PricingAuthorization.NotAuthorized ||
            (query.Purpose == PricingPurpose.Execution &&
                (snapshot.ProcessingTier != ProcessingTiers.Standard ||
                 snapshot.Authorization != PricingAuthorization.ExecutionApproved ||
                 snapshot.RegionEligibility != PricingRegionEligibility.Supported)))
            return new(PricingResolutionStatus.Unauthorized);

        return new(PricingResolutionStatus.Found, snapshot);
    }

    private static void ValidateSnapshot(ModelPricingSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.InputPricePerMillionTokens is null ||
            snapshot.OutputPricePerMillionTokens is null)
            throw new ArgumentException("Required input or output pricing rate is missing.");

        if (snapshot.InputPricePerMillionTokens <= 0 ||
            snapshot.OutputPricePerMillionTokens <= 0)
            throw new ArgumentException("Input and output pricing rates must be positive.");

        if (snapshot.Authorization == PricingAuthorization.ExecutionApproved)
        {
            if (snapshot.BillingProfile != PricingBillingProfile.StandardTextTokens)
                throw new ArgumentException("Execution-approved snapshots require the StandardTextTokens billing profile.");
            if (snapshot.CachedInputPricePerMillionTokens is null)
                throw new ArgumentException("Execution-approved snapshots require cached-read pricing.");
            if (snapshot.RegionEligibility != PricingRegionEligibility.Supported)
                throw new ArgumentException("Execution-approved snapshots require a supported region eligibility.");

            var cacheWrite = snapshot.FindCacheWritePrice(CacheWriteRetention.ThirtyMinutes);
            if (cacheWrite.Status != CacheWritePriceStatus.Found || cacheWrite.PricePerMillionTokens is null)
                throw new ArgumentException("Execution-approved snapshots require 30-minute cache-write pricing.");
        }

        if (snapshot.PricingId == Guid.Empty ||
            string.IsNullOrWhiteSpace(snapshot.Provider) ||
            string.IsNullOrWhiteSpace(snapshot.Model) ||
            !ProcessingTiers.IsSupported(snapshot.ProcessingTier) ||
            string.IsNullOrWhiteSpace(snapshot.Region) ||
            snapshot.Currency != "USD" ||
            snapshot.EffectiveFrom == default ||
            (snapshot.EffectiveUntil is { } end && end <= snapshot.EffectiveFrom) ||
            (snapshot.ProviderEffectiveFrom is { } providerStart &&
                (providerStart == default || providerStart > snapshot.EffectiveFrom)) ||
            snapshot.MinimumInputTokens < 0 ||
            (snapshot.MaximumInputTokens is { } max && max < snapshot.MinimumInputTokens) ||
            (snapshot.MaximumSupportedInputTokens is { } modelMax && modelMax < 0) ||
            snapshot.BillingProfile != PricingBillingProfile.StandardTextTokens ||
            snapshot.CachedInputPricePerMillionTokens is < 0 ||
            snapshot.CachedInputPricePerMillionTokens > snapshot.InputPricePerMillionTokens ||
            snapshot.CacheWritePrices.Any(x => x.Key != CacheWriteRetention.ThirtyMinutes || x.Value is null or < 0) ||
            snapshot.RegionEligibility is not (PricingRegionEligibility.Supported or PricingRegionEligibility.Unsupported) ||
            snapshot.Authorization is not (PricingAuthorization.ResearchOnly or PricingAuthorization.NotAuthorized or
                PricingAuthorization.EstimationOnly or PricingAuthorization.ExecutionApproved) ||
            (snapshot.ProcessingTier == ProcessingTiers.Fast && snapshot.Authorization == PricingAuthorization.ExecutionApproved) ||
            (snapshot.Region != "Global" && snapshot.Authorization == PricingAuthorization.ExecutionApproved) ||
            string.IsNullOrWhiteSpace(snapshot.SourceReference) ||
            snapshot.VerifiedAt == default(DateTimeOffset) ||
            snapshot.ApprovedAt == default(DateTimeOffset))
            throw new ArgumentException("Invalid snapshot dimensions, interval, rates, authorization or provenance.");

        var hasApproval = !string.IsNullOrWhiteSpace(snapshot.ApprovedBy) &&
            snapshot.ApprovedAt.HasValue && !string.IsNullOrWhiteSpace(snapshot.ApprovalReference);
        var hasAnyApproval = snapshot.ApprovedBy is not null || snapshot.ApprovedAt.HasValue ||
            snapshot.ApprovalReference is not null;
        if ((hasAnyApproval && !hasApproval) ||
            (snapshot.Authorization is PricingAuthorization.EstimationOnly or PricingAuthorization.ExecutionApproved &&
                (!hasApproval || snapshot.VerifiedAt is null)) ||
            (snapshot.ApprovedAt is { } approved && approved > snapshot.EffectiveFrom) ||
            (snapshot.VerifiedAt is { } verified && verified > snapshot.EffectiveFrom))
            throw new ArgumentException("Invalid or missing verification or approval evidence.");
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

        return _entries.Where(entry => entry.Legacy is not null).Select(entry => entry.Legacy!)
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