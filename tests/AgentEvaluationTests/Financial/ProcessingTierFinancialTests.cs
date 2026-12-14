using System.Globalization;
using Organization.Application.Services.Financial;
using Organization.Contracts.Financial;
using Organization.Infrastructure.Financial;
using Xunit;

namespace AgentEvaluationTests.Financial;

public sealed class ProcessingTierFinancialTests
{
    private static UsageCostCalculator CreateCalculator() => new(
        new InMemoryModelPricingCatalog(
        [
            FinancialTestData.CreatePricing(),
            FinancialTestData.CreatePricing(inputRate: 5m, cachedRate: 1m,
                outputRate: 20m, processingTier: ProcessingTiers.Fast)
        ]));

    [Fact]
    public void FIN_TIER_001_DistinctTiersCanCoexist()
    {
        var catalog = new InMemoryModelPricingCatalog(
        [FinancialTestData.CreatePricing(), FinancialTestData.CreatePricing(processingTier: ProcessingTiers.Fast)]);
        Assert.NotNull(catalog.Find("Mock", "test-model", ProcessingTiers.Standard, FinancialTestData.EffectiveDate));
        Assert.NotNull(catalog.Find("Mock", "test-model", ProcessingTiers.Fast, FinancialTestData.EffectiveDate));
    }

    [Theory]
    [InlineData("Standard", "Standard", "0.0071", false)]
    [InlineData("Fast", "Fast", "0.0142", false)]
    [InlineData("Fast", "Standard", "0.0071", true)]
    [InlineData("Standard", "Fast", "0.0142", true)]
    public void FIN_TIER_002_ActualTierDeterminesPricing(string requested, string actual, string expectedCost, bool estimated)
    {
        var result = CreateCalculator().Calculate(FinancialTestData.CreateUsage(requestedTier: requested, actualTier: actual));
        Assert.Equal(decimal.Parse(expectedCost, CultureInfo.InvariantCulture), result.TotalCost);
        Assert.Equal(actual, result.PricingProcessingTier);
        Assert.Equal(requested, result.RequestedProcessingTier);
        Assert.Equal(actual, result.ActualProcessingTier);
        Assert.Equal(estimated, result.Reason!.Contains(
            "Actual processing tier differs from the requested processing tier.", StringComparison.Ordinal));
        Assert.Equal(UsageCostStatus.Estimated, result.Status);
    }

    [Fact]
    public void FIN_TIER_003_MissingActualTierIsEstimated()
    {
        var result = CreateCalculator().Calculate(FinancialTestData.CreateUsage(actualTier: null));
        Assert.Equal(UsageCostStatus.Estimated, result.Status);
        Assert.Equal(0.0071m, result.TotalCost);
        Assert.Null(result.ActualProcessingTier);
    }

    [Fact]
    public void FIN_TIER_004_MissingBothTiersIsUnknown()
    {
        var result = CreateCalculator().Calculate(FinancialTestData.CreateUsage(requestedTier: null, actualTier: null));
        Assert.Equal(UsageCostStatus.IncompleteUsage, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Theory]
    [InlineData("Unsupported:flex")]
    [InlineData("Unsupported:auto")]
    [InlineData("Unsupported:ConflictingResponseTiers")]
    public void FIN_TIER_005_UnsupportedTierIsUnknown(string actualTier)
    {
        var result = CreateCalculator().Calculate(FinancialTestData.CreateUsage(actualTier: actualTier));
        Assert.Equal(UsageCostStatus.UnsupportedPricing, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Fact]
    public void FIN_TIER_006_MissingTierPricingDoesNotFallback()
    {
        var calculator = new UsageCostCalculator(new InMemoryModelPricingCatalog([FinancialTestData.CreatePricing()]));
        var result = calculator.Calculate(FinancialTestData.CreateUsage(actualTier: ProcessingTiers.Fast));
        Assert.Equal(UsageCostStatus.MissingPricing, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Fact]
    public void FIN_TIER_007_UnsupportedContextIsUnknown()
    {
        var calculator = new UsageCostCalculator(new InMemoryModelPricingCatalog([FinancialTestData.CreatePricing(maximumInputTokens: 272000)]));
        var result = calculator.Calculate(FinancialTestData.CreateUsage(input: 272001, output: 500, total: 272501));
        Assert.Equal(UsageCostStatus.UnsupportedPricing, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Fact]
    public void FIN_TIER_008_AdditionalBillingRequiresEstimate()
    {
        var calculator = new UsageCostCalculator(new InMemoryModelPricingCatalog([FinancialTestData.CreatePricing(requiresReconciliation: true)]));
        var result = calculator.Calculate(FinancialTestData.CreateUsage());
        Assert.Equal(UsageCostStatus.Estimated, result.Status);
        Assert.Equal(0.0071m, result.TotalCost);
    }

    [Fact]
    public void FIN_TIER_009_LunaStandardArithmetic()
    {
        var calculator = new UsageCostCalculator(new InMemoryModelPricingCatalog(
        [FinancialTestData.CreatePricing(provider: "OpenAI", model: "gpt-6-luna", inputRate: 0.10m,
            cachedRate: 0.01m, outputRate: 0.50m, maximumInputTokens: 272000, requiresReconciliation: true)]));
        var usage = FinancialTestData.CreateUsage(actualModel: "gpt-6-luna", requestedModel: "gpt-6-luna") with { Provider = "OpenAI" };
        var result = calculator.Calculate(usage);
        Assert.Equal(0.000080m, result.InputCost);
        Assert.Equal(0.000002m, result.CachedInputCost);
        Assert.Equal(0.000250m, result.OutputCost);
        Assert.Equal(0.000332m, result.TotalCost);
        Assert.Equal(UsageCostStatus.Estimated, result.Status);
    }

    [Theory]
    [InlineData("ApprovedBy")]
    [InlineData("ApprovedAt")]
    [InlineData("ApprovalReference")]
    [InlineData("VerifiedAt")]
    public void FIN_TIER_010_ApprovalEvidenceIsRequired(string missingField)
    {
        var pricing = FinancialTestData.CreatePricing();
        pricing = missingField switch
        {
            "ApprovedBy" => pricing with { ApprovedBy = null },
            "ApprovedAt" => pricing with { ApprovedAt = null },
            "ApprovalReference" => pricing with { ApprovalReference = null },
            "VerifiedAt" => pricing with { VerifiedAt = null },
            _ => throw new ArgumentOutOfRangeException(nameof(missingField))
        };
        Assert.ThrowsAny<ArgumentException>(() => new InMemoryModelPricingCatalog([pricing]));
    }

    [Fact]
    public void FIN_TIER_011_BackdatedApprovalRejected()
    {
        var pricing = FinancialTestData.CreatePricing() with { ApprovedAt = FinancialTestData.EffectiveDate.AddDays(1) };
        Assert.ThrowsAny<ArgumentException>(() => new InMemoryModelPricingCatalog([pricing]));
    }

    [Fact]
    public void FIN_TIER_012_UnknownProviderDateAllowed()
    {
        var pricing = FinancialTestData.CreatePricing() with { ProviderEffectiveFrom = null };
        var catalog = new InMemoryModelPricingCatalog([pricing]);
        Assert.NotNull(catalog.Find("Mock", "test-model", ProcessingTiers.Standard, FinancialTestData.EffectiveDate));
    }
}
