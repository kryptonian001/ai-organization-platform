using Organization.Contracts.Financial;
using Organization.Infrastructure.Financial;
using Xunit;

namespace AgentEvaluationTests.Financial;

public sealed class ModelPricingCatalogTests
{
    [Fact]
    public void FindsTierSpecificPricingAtSameEffectiveTime()
    {
        var standard = FinancialTestData.CreatePricing();
        var fast = FinancialTestData.CreatePricing() with
        {
            ProcessingTier = ProcessingTiers.Fast,
            InputPricePerMillionTokens = 5m
        };
        var catalog = new InMemoryModelPricingCatalog([standard, fast]);

        Assert.Equal(standard, catalog.Find(
            standard.Provider, standard.Model, ProcessingTiers.Standard, standard.EffectiveFrom));
        Assert.Equal(fast, catalog.Find(
            fast.Provider, fast.Model, ProcessingTiers.Fast, fast.EffectiveFrom));
        Assert.Null(catalog.Find(
            fast.Provider, fast.Model, "Unsupported", fast.EffectiveFrom));
    }

    [Fact]
    public void FIN_CAT_001_FindsMatchingPricing()
    {
        var price = FinancialTestData.CreatePricing();

        var catalog =
            new InMemoryModelPricingCatalog([price]);

        var result = catalog.Find(
            price.Provider,
            price.Model,
            price.ProcessingTier!,
            price.EffectiveFrom);

        Assert.Equal(price, result);
    }

    [Fact]
    public void FIN_CAT_002_SelectsHistoricalPricing()
    {
        var original =
            FinancialTestData.CreatePricing();

        var updated =
            FinancialTestData.CreatePricing(
                inputRate: 5m,
                effectiveFrom:
                    original.EffectiveFrom.AddMonths(6));

        var catalog =
            new InMemoryModelPricingCatalog(
                [original, updated]);

        Assert.Equal(
            original,
            catalog.Find(
                original.Provider,
                original.Model,
                original.ProcessingTier!,
                updated.EffectiveFrom.AddTicks(-1)));

        Assert.Equal(
            updated,
            catalog.Find(
                updated.Provider,
                updated.Model,
                updated.ProcessingTier!,
                updated.EffectiveFrom));
    }

    [Fact]
    public void FIN_CAT_003_RejectsFuturePricing()
    {
        var price = FinancialTestData.CreatePricing();

        var catalog =
            new InMemoryModelPricingCatalog([price]);

        Assert.Null(catalog.Find(
            price.Provider,
            price.Model,
            price.ProcessingTier!,
            price.EffectiveFrom.AddTicks(-1)));
    }

    [Fact]
    public void FIN_CAT_004_UnknownModelReturnsNull()
    {
        var price = FinancialTestData.CreatePricing();

        var catalog =
            new InMemoryModelPricingCatalog([price]);

        Assert.Null(catalog.Find(
            price.Provider,
            "unknown-model",
            price.ProcessingTier!,
            price.EffectiveFrom));
    }

    [Fact]
    public void FIN_CAT_005_ProviderIsolation()
    {
        var price = FinancialTestData.CreatePricing();

        var catalog =
            new InMemoryModelPricingCatalog([price]);

        Assert.Null(catalog.Find(
            "AnotherProvider",
            price.Model,
            price.ProcessingTier!,
            price.EffectiveFrom));
    }

    [Fact]
    public void FIN_CAT_006_DuplicateVersionRejected()
    {
        var first = FinancialTestData.CreatePricing();

        var second = FinancialTestData.CreatePricing();

        Assert.Throws<ArgumentException>(
            () => new InMemoryModelPricingCatalog(
                [first, second]));
    }

    [Theory]
    [InlineData(-1, 0, 10)]
    [InlineData(2, -1, 10)]
    [InlineData(2, 1, -1)]
    [InlineData(2, 3, 10)]
    public void FIN_CAT_007_InvalidRatesRejected(
        int input,
        int cached,
        int output)
    {
        var price = FinancialTestData.CreatePricing(
            inputRate: input,
            cachedRate: cached,
            outputRate: output);

        Assert.Throws<ArgumentException>(
            () => new InMemoryModelPricingCatalog(
                [price]));
    }

    [Fact]
    public void FIN_CAT_008_DuplicatePricingIdRejected()
    {
        var first = FinancialTestData.CreatePricing();

        var second = first with
        {
            Model = "another-model"
        };

        Assert.Throws<ArgumentException>(
            () => new InMemoryModelPricingCatalog(
                [first, second]));
    }

    [Fact]
    public void FIN_CAT_009_EmptyCatalogReturnsNull()
    {
        var catalog =
            new InMemoryModelPricingCatalog([]);

        Assert.Null(catalog.Find(
            "Mock",
            "test-model",
            ProcessingTiers.Standard,
            FinancialTestData.EffectiveDate));
    }

    [Fact]
    public void FIN_CAT_010_ProviderMatchingIgnoresCase()
    {
        var price = FinancialTestData.CreatePricing();

        var catalog =
            new InMemoryModelPricingCatalog([price]);

        Assert.Equal(
            price,
            catalog.Find(
                "mock",
                price.Model,
                price.ProcessingTier!,
                price.EffectiveFrom));
    }

    [Fact]
    public void FIN_CAT_011_ModelMatchingIsExact()
    {
        var price = FinancialTestData.CreatePricing();

        var catalog =
            new InMemoryModelPricingCatalog([price]);

        Assert.Null(catalog.Find(
            price.Provider,
            "TEST-MODEL",
            price.ProcessingTier!,
            price.EffectiveFrom));
    }
}