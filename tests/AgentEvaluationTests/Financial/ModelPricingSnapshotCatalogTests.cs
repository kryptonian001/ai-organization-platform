using Organization.Contracts.Financial;
using Organization.Infrastructure.Financial;
using System.Text.Json;

namespace AgentEvaluationTests.Financial;

public sealed class ModelPricingSnapshotCatalogTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 13, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Approval = new(2026, 12, 12, 7, 3, 5, TimeSpan.Zero);
    private static readonly DateTimeOffset Verification = new(2026, 12, 12, 20, 16, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset End = Start.AddDays(10);

    private static ModelPricingSnapshot Snapshot(
        Guid? id = null, string provider = "Provider", string model = "Model",
        string tier = ProcessingTiers.Standard, string region = "Global", string currency = "USD",
        DateTimeOffset? from = null, DateTimeOffset? until = null, DateTimeOffset? providerFrom = null,
        long min = 0, long? max = null, long? modelMax = null,
        decimal? input = 1.234567890123456789m, decimal? cached = 0.1m, decimal? output = 3m,
        IEnumerable<KeyValuePair<CacheWriteRetention, decimal?>>? cacheWrites = null,
        PricingBillingProfile profile = PricingBillingProfile.StandardTextTokens,
        PricingRegionEligibility regionEligibility = PricingRegionEligibility.Supported,
        PricingAuthorization authorization = PricingAuthorization.ExecutionApproved,
        string source = "synthetic", DateTimeOffset? verified = null, string? approvedBy = "owner",
        DateTimeOffset? approved = null, string? approvalReference = "approval") =>
        new(id ?? Guid.NewGuid(), provider, model, tier, region, currency,
            from ?? Start, until, providerFrom, min, max, modelMax, input, cached, output,
            cacheWrites ?? (authorization == PricingAuthorization.ExecutionApproved
                ? [new KeyValuePair<CacheWriteRetention, decimal?>(CacheWriteRetention.ThirtyMinutes, 0.75m)]
                : []),
            profile, regionEligibility, authorization, source,
            verified ?? Verification, approvedBy, approved ?? Approval, approvalReference);

    private static ModelPricingSnapshot WithoutEvidence(PricingAuthorization authorization) =>
        new(Guid.NewGuid(), "Provider", "Model", ProcessingTiers.Standard, "Global", "USD",
            Start, null, null, 0, null, null, 1m, null, 2m, [],
            PricingBillingProfile.StandardTextTokens, PricingRegionEligibility.Supported,
            authorization, "research", null, null, null, null);

    private static ModelPricingQuery Query(DateTimeOffset? at = null, long? tokens = 0,
        string provider = "Provider", string model = "Model", string tier = ProcessingTiers.Standard,
        string region = "Global", string currency = "USD", PricingPurpose purpose = PricingPurpose.Execution) =>
        new(provider, model, tier, region, currency, tokens, at ?? Start, purpose);

    private static InMemoryModelPricingCatalog Catalog(params ModelPricingSnapshot[] snapshots) => new([], snapshots);

    [Fact]
    public void EachBandHasIdentityAndInclusiveBoundariesWithFiniteModelMaximum()
    {
        var shortBand = Snapshot(max: 200_000, modelMax: 922_000);
        var longBand = Snapshot(min: 200_001, max: 922_000, modelMax: 922_000, input: 5m);
        var catalog = Catalog(shortBand, longBand);
        Assert.Same(shortBand, catalog.Resolve(Query(tokens: 200_000)).Snapshot);
        Assert.Same(longBand, catalog.Resolve(Query(tokens: 200_001)).Snapshot);
        Assert.Same(longBand, catalog.Resolve(Query(tokens: 922_000)).Snapshot);
        Assert.Equal(PricingResolutionStatus.Missing, catalog.Resolve(Query(tokens: 922_001)).Status);
        Assert.Same(shortBand, catalog.FindSnapshot(shortBand.PricingId).Snapshot);
        Assert.Same(longBand, catalog.FindSnapshot(longBand.PricingId).Snapshot);
        Assert.NotEqual(shortBand.PricingId, longBand.PricingId);
        Assert.Equal(1.234567890123456789m, shortBand.InputPricePerMillionTokens);
    }

    [Fact]
    public void LongMaxBoundaryIsSafe()
    {
        var lower = Snapshot(max: long.MaxValue - 1);
        var upper = Snapshot(min: long.MaxValue);
        var catalog = Catalog(lower, upper);
        Assert.Same(lower, catalog.Resolve(Query(tokens: long.MaxValue - 1)).Snapshot);
        Assert.Same(upper, catalog.Resolve(Query(tokens: long.MaxValue)).Snapshot);
    }

    [Fact]
    public void SerializationPreservesDecimalPrecisionAndDuplicateBandsAreRejected()
    {
        var snapshot = Snapshot(input: 0.1234567890123456789012345678m, cached: null);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(snapshot));
        Assert.Equal(0.1234567890123456789012345678m,
            json.RootElement.GetProperty(nameof(ModelPricingSnapshot.InputPricePerMillionTokens)).GetDecimal());
        Assert.Throws<ArgumentException>(() => Catalog(snapshot, snapshot));
        Assert.Throws<ArgumentException>(() => Catalog(snapshot, Snapshot()));
    }

    [Fact]
    public void ValidatesEveryTimeSliceRatherThanRequiringIdenticalBandVersions()
    {
        var shortBand = Snapshot(max: 99, modelMax: 199);
        var longOld = Snapshot(min: 100, max: 199, modelMax: 199, until: End);
        var longNew = Snapshot(min: 100, max: 199, modelMax: 199, from: End);
        var catalog = Catalog(shortBand, longOld, longNew);
        Assert.Same(longOld, catalog.Resolve(Query(End.AddTicks(-1), 100)).Snapshot);
        Assert.Same(longNew, catalog.Resolve(Query(End, 100)).Snapshot);
        Assert.Same(shortBand, catalog.Resolve(Query(End, 99)).Snapshot);
        Assert.Throws<ArgumentException>(() => Catalog(shortBand, longOld));
        Assert.Throws<ArgumentException>(() => Catalog(shortBand, longOld, Snapshot(min: 100, max: 199, modelMax: 199, from: End.AddTicks(-1))));
        Assert.Throws<ArgumentException>(() => Catalog(shortBand, longOld, Snapshot(min: 100, max: 199, modelMax: 199, from: End.AddTicks(1))));
        Assert.Throws<ArgumentException>(() => Catalog(Snapshot(max: 100, modelMax: 199), Snapshot(min: 100, max: 199, modelMax: 199)));
        Assert.Throws<ArgumentException>(() => Catalog(Snapshot(max: 99, modelMax: 199), Snapshot(min: 101, max: 199, modelMax: 199)));
        Assert.Throws<ArgumentException>(() => Catalog(Snapshot(max: 99, modelMax: 199), Snapshot(min: 100, max: 200, modelMax: 200)));
    }

    [Fact]
    public void HistoricalSnapshotRemainsUnchangedAfterNewVersionIsAdded()
    {
        var old = Snapshot(until: End);
        var originalCatalog = Catalog(old);
        var original = originalCatalog.FindSnapshot(old.PricingId).Snapshot;
        var originalJson = JsonSerializer.Serialize(original);
        var newer = Snapshot(from: End, input: 8m);
        var updatedCatalog = Catalog(old, newer);

        Assert.Same(original, updatedCatalog.FindSnapshot(old.PricingId).Snapshot);
        Assert.Equal(originalJson, JsonSerializer.Serialize(updatedCatalog.FindSnapshot(old.PricingId).Snapshot));
        Assert.Same(old, updatedCatalog.Resolve(Query(End.AddTicks(-1))).Snapshot);
        Assert.Same(newer, updatedCatalog.Resolve(Query(End)).Snapshot);
    }

    [Fact]
    public void ExactDimensionsAndTimeAreEnforced()
    {
        var first = Snapshot(until: End);
        var next = Snapshot(from: End);
        var west = Snapshot(region: "west", authorization: PricingAuthorization.EstimationOnly);
        var catalog = Catalog(first, next, west);
        Assert.Equal(PricingResolutionStatus.Missing, catalog.Resolve(Query(Start.AddTicks(-1))).Status);
        Assert.Same(first, catalog.Resolve(Query(End.AddTicks(-1))).Snapshot);
        Assert.Same(next, catalog.Resolve(Query(End)).Snapshot);
        Assert.Same(west, catalog.Resolve(Query(region: "west", purpose: PricingPurpose.Estimation)).Snapshot);
        Assert.Equal(PricingResolutionStatus.Unauthorized, catalog.Resolve(Query(region: "west")).Status);
        Assert.Equal(PricingResolutionStatus.Missing, catalog.Resolve(Query(provider: "provider")).Status);
        Assert.Equal(PricingResolutionStatus.Missing, catalog.Resolve(Query(model: "model")).Status);
        Assert.Equal(PricingResolutionStatus.Missing, catalog.Resolve(Query(model: "unknown-model")).Status);
        Assert.Equal(PricingResolutionStatus.Missing, catalog.Resolve(Query(region: "WEST")).Status);
        Assert.Equal(PricingResolutionStatus.Invalid, catalog.Resolve(Query(currency: "usd")).Status);
        Assert.Equal(PricingResolutionStatus.Missing, Catalog(first).Resolve(Query(End)).Status);
    }

    [Fact]
    public void CacheWriteRetentionIsDeepCopiedAndMissingNeverBecomesZero()
    {
        var prices = new Dictionary<CacheWriteRetention, decimal?> { [CacheWriteRetention.ThirtyMinutes] = 0.75m };
        var snapshot = Snapshot(cacheWrites: prices);
        var entries = new List<ModelPricingSnapshot> { snapshot };
        var catalog = new InMemoryModelPricingCatalog([], entries);
        prices[CacheWriteRetention.ThirtyMinutes] = 1m;
        entries.Clear();
        var stored = catalog.Resolve(Query()).Snapshot!;
        Assert.Equal(0.75m, stored.FindCacheWritePrice(CacheWriteRetention.ThirtyMinutes).PricePerMillionTokens);
        Assert.Equal(CacheWritePriceStatus.Found, stored.FindCacheWritePrice(CacheWriteRetention.ThirtyMinutes).Status);
        Assert.Equal(CacheWritePriceStatus.Unsupported, stored.FindCacheWritePrice(CacheWriteRetention.TwelveHours).Status);
        Assert.Equal(CacheWritePriceStatus.Unsupported, stored.FindCacheWritePrice((CacheWriteRetention)99).Status);
        Assert.Null(stored.FindCacheWritePrice(CacheWriteRetention.TwelveHours).PricePerMillionTokens);
        Assert.Throws<NotSupportedException>(() =>
            ((IDictionary<CacheWriteRetention, decimal?>)stored.CacheWritePrices)[CacheWriteRetention.ThirtyMinutes] = 5m);
        var absent = Snapshot(cacheWrites: []).FindCacheWritePrice(CacheWriteRetention.ThirtyMinutes);
        Assert.Equal(CacheWritePriceStatus.Missing, absent.Status);
        Assert.Null(absent.PricePerMillionTokens);
        Assert.All(typeof(ModelPricingSnapshot).GetProperties(), property => Assert.False(property.CanWrite));
    }

    [Fact]
    public void ProviderDateOptionalAndVerificationMayFollowApproval()
    {
        var snapshot = Snapshot();
        Assert.Null(snapshot.ProviderEffectiveFrom);
        Assert.True(snapshot.ApprovedAt < snapshot.VerifiedAt);
        _ = Catalog(snapshot, Snapshot(model: "other", providerFrom: Start.AddDays(-1)));
        Assert.Throws<ArgumentException>(() => Catalog(Snapshot(providerFrom: Start.AddTicks(1))));
        Assert.Throws<ArgumentException>(() => Catalog(Snapshot(providerFrom: default(DateTimeOffset))));
        Assert.Throws<ArgumentException>(() => Catalog(Snapshot(verified: Start.AddTicks(1))));
        Assert.Throws<ArgumentException>(() => Catalog(Snapshot(approved: Start.AddTicks(1))));
    }

    [Fact]
    public void AuthorizationAndRegionFailClosed()
    {
        foreach (var category in new[] { PricingAuthorization.ResearchOnly, PricingAuthorization.NotAuthorized })
        {
            var catalog = Catalog(WithoutEvidence(category));
            Assert.Equal(PricingResolutionStatus.Unauthorized, catalog.Resolve(Query()).Status);
            Assert.Equal(PricingResolutionStatus.Unauthorized, catalog.Resolve(Query(purpose: PricingPurpose.Estimation)).Status);
        }
        Assert.Throws<ArgumentException>(() => Catalog(WithoutEvidence(PricingAuthorization.ExecutionApproved)));
        Assert.Throws<ArgumentException>(() => Catalog(WithoutEvidence(PricingAuthorization.EstimationOnly)));
        Assert.Throws<ArgumentException>(() => Catalog(Snapshot(approvedBy: null)));
        var estimate = Catalog(Snapshot(authorization: PricingAuthorization.EstimationOnly));
        Assert.Equal(PricingResolutionStatus.Unauthorized, estimate.Resolve(Query()).Status);
        Assert.Equal(PricingResolutionStatus.Found, estimate.Resolve(Query(purpose: PricingPurpose.Estimation)).Status);
        var fast = Catalog(Snapshot(tier: ProcessingTiers.Fast, authorization: PricingAuthorization.EstimationOnly));
        Assert.Equal(PricingResolutionStatus.Unauthorized, fast.Resolve(Query(tier: ProcessingTiers.Fast)).Status);
        Assert.Equal(PricingResolutionStatus.Found, fast.Resolve(Query(tier: ProcessingTiers.Fast, purpose: PricingPurpose.Estimation)).Status);
        Assert.Throws<ArgumentException>(() => Catalog(Snapshot(tier: ProcessingTiers.Fast)));
        Assert.Throws<ArgumentException>(() => Catalog(Snapshot(region: "west")));
        var unsupportedRegion = Catalog(Snapshot(regionEligibility: PricingRegionEligibility.Unsupported,
            authorization: PricingAuthorization.EstimationOnly));
        Assert.Equal(PricingResolutionStatus.Unauthorized, unsupportedRegion.Resolve(Query()).Status);
        Assert.Equal(PricingResolutionStatus.Found, unsupportedRegion.Resolve(Query(purpose: PricingPurpose.Estimation)).Status);
        Assert.Throws<ArgumentException>(() => Catalog(Snapshot(regionEligibility: PricingRegionEligibility.Unsupported)));
    }

    [Fact]
    public void RejectsInvalidIdentityIntervalsRatesAndCacheCategories()
    {
        ModelPricingSnapshot[] invalid =
        [
            Snapshot(id: Guid.Empty), Snapshot(provider: ""), Snapshot(model: " "), Snapshot(tier: "fast"),
            Snapshot(region: ""), Snapshot(currency: "EUR"), Snapshot(until: Start), Snapshot(min: -1),
            Snapshot(max: -1), Snapshot(modelMax: -1), Snapshot(max: 2, modelMax: 1),
            Snapshot(input: null), Snapshot(input: 0), Snapshot(input: -1),
            Snapshot(output: null), Snapshot(output: 0), Snapshot(output: -1),
            Snapshot(cached: null, cacheWrites: []),
            Snapshot(cached: -1), Snapshot(input: 1, cached: 2),
            Snapshot(cacheWrites: []),
            Snapshot(profile: (PricingBillingProfile)99), Snapshot(regionEligibility: (PricingRegionEligibility)0),
            Snapshot(authorization: (PricingAuthorization)0), Snapshot(source: ""),
            Snapshot(cacheWrites: [new(CacheWriteRetention.ThirtyMinutes, null)]),
            Snapshot(cacheWrites: [new(CacheWriteRetention.ThirtyMinutes, -1m)]),
            Snapshot(cacheWrites: [new(CacheWriteRetention.TwelveHours, 1m)]),
            Snapshot(cacheWrites: [new((CacheWriteRetention)99, 1m)])
        ];
        foreach (var snapshot in invalid)
            Assert.Throws<ArgumentException>(() => Catalog(snapshot));
        var zero = Snapshot(cached: 0m, cacheWrites: [new(CacheWriteRetention.ThirtyMinutes, 0m)]);
        Assert.Equal(0m, Catalog(zero).Resolve(Query()).Snapshot!.FindCacheWritePrice(CacheWriteRetention.ThirtyMinutes).PricePerMillionTokens);
    }

    [Fact]
    public void MissingRequiredRateAndExplicitZeroHaveDistinctErrors()
    {
        var missing = Assert.Throws<ArgumentException>(() => Catalog(Snapshot(input: null)));
        var zero = Assert.Throws<ArgumentException>(() => Catalog(Snapshot(input: 0m)));
        Assert.Contains("missing", missing.Message, StringComparison.Ordinal);
        Assert.Contains("positive", zero.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsDuplicateIdsAndPreservesLegacyCompatibilityAndLookup()
    {
        var legacy = FinancialTestData.CreatePricing();
        var later = FinancialTestData.CreatePricing(effectiveFrom: legacy.EffectiveFrom.AddDays(1));
        var current = Snapshot();
        var catalog = new InMemoryModelPricingCatalog([legacy, later], [current]);
        Assert.Equal(later, catalog.Find(legacy.Provider.ToLowerInvariant(), legacy.Model,
            legacy.ProcessingTier!, later.EffectiveFrom.AddYears(10)));
        Assert.Equal(legacy, catalog.FindSnapshot(legacy.PricingId).LegacyPricing);
        Assert.Equal(later, catalog.FindSnapshot(later.PricingId).LegacyPricing);
        Assert.Same(current, catalog.FindSnapshot(current.PricingId).Snapshot);
        Assert.Equal(PricingResolutionStatus.Missing, catalog.Resolve(Query(provider: legacy.Provider, model: legacy.Model)).Status);
        Assert.Throws<ArgumentException>(() => Catalog(current, Snapshot(id: current.PricingId, model: "other")));
        Assert.Throws<ArgumentException>(() => new InMemoryModelPricingCatalog([legacy], [Snapshot(id: legacy.PricingId)]));
    }

    [Fact]
    public void LegacyAndSnapshotRatesCannotConflictForOverlappingCoverage()
    {
        var legacy = FinancialTestData.CreatePricing(maximumInputTokens: 272000);
        var consistent = Snapshot(provider: legacy.Provider, model: legacy.Model,
            max: 272000, modelMax: 272000, input: legacy.InputPricePerMillionTokens,
            cached: legacy.CachedInputPricePerMillionTokens, output: legacy.OutputPricePerMillionTokens);
        var conflicting = Snapshot(provider: legacy.Provider, model: legacy.Model,
            max: 272000, modelMax: 272000, input: 99m,
            cached: legacy.CachedInputPricePerMillionTokens, output: legacy.OutputPricePerMillionTokens);

        _ = new InMemoryModelPricingCatalog([legacy], [consistent]);
        Assert.Throws<ArgumentException>(() => new InMemoryModelPricingCatalog([legacy], [conflicting]));
        var later = FinancialTestData.CreatePricing(inputRate: 99m, maximumInputTokens: 272000,
            effectiveFrom: End);
        Assert.Throws<ArgumentException>(() => new InMemoryModelPricingCatalog([legacy, later], [consistent]));
        var expired = Snapshot(provider: legacy.Provider, model: legacy.Model, until: End,
            max: 272000, modelMax: 272000, input: legacy.InputPricePerMillionTokens,
            cached: legacy.CachedInputPricePerMillionTokens, output: legacy.OutputPricePerMillionTokens);
        _ = new InMemoryModelPricingCatalog([legacy, later], [expired]);
    }

    [Fact]
    public void UnknownAndInvalidQueriesFailClosed()
    {
        var catalog = Catalog(Snapshot());
        Assert.Equal(PricingResolutionStatus.Invalid, catalog.Resolve(null).Status);
        Assert.Equal(PricingResolutionStatus.Invalid, catalog.Resolve(Query(tokens: null)).Status);
        Assert.Equal(PricingResolutionStatus.Invalid, catalog.Resolve(Query(tokens: -1)).Status);
        Assert.Equal(PricingResolutionStatus.Invalid, catalog.Resolve(Query(provider: " ")).Status);
        Assert.Equal(PricingResolutionStatus.Invalid, catalog.Resolve(Query(tier: "unknown")).Status);
        Assert.Equal(PricingResolutionStatus.Invalid, catalog.Resolve(Query(purpose: (PricingPurpose)99)).Status);
        Assert.Equal(PricingResolutionStatus.Invalid, catalog.Resolve(Query(at: default(DateTimeOffset))).Status);
        Assert.Equal(PricingResolutionStatus.Invalid, catalog.FindSnapshot(Guid.Empty).Status);
        Assert.Equal(PricingResolutionStatus.Missing, catalog.FindSnapshot(Guid.NewGuid()).Status);
    }
}
