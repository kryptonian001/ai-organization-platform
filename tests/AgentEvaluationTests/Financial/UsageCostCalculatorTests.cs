using Organization.Application.Services.Financial;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;
using Organization.Infrastructure.Financial;
using Xunit;

namespace AgentEvaluationTests.Financial;

public sealed class UsageCostCalculatorTests
{
    private static UsageCostCalculator CreateCalculator(
        params ModelPricing[] prices)
    {
        if (prices.Length == 0)
        {
            prices =
                [FinancialTestData.CreatePricing()];
        }

        return new UsageCostCalculator(
            new InMemoryModelPricingCatalog(prices));
    }

    [Fact]
    public void UsesActualTierOverRequestedTier()
    {
        var standard = FinancialTestData.CreatePricing();
        var fast = FinancialTestData.CreatePricing(inputRate: 5m) with
        {
            ProcessingTier = ProcessingTiers.Fast
        };
        var calculator = CreateCalculator(standard, fast);
        var usage = FinancialTestData.CreateUsage(cached: 0) with
        {
            RequestedProcessingTier = ProcessingTiers.Standard,
            ActualProcessingTier = ProcessingTiers.Fast
        };

        var result = calculator.Calculate(usage);

        Assert.Equal(UsageCostStatus.Estimated, result.Status);
        Assert.Contains(
            "Actual processing tier differs",
            result.Reason);
        Assert.Equal(fast.PricingId, result.PricingId);
        Assert.Equal(0.010m, result.TotalCost);
        Assert.Equal(ProcessingTiers.Standard, result.RequestedProcessingTier);
        Assert.Equal(ProcessingTiers.Fast, result.ActualProcessingTier);
        Assert.Equal(ProcessingTiers.Fast, result.PricingProcessingTier);
    }

    [Fact]
    public void MissingActualTierUsesRequestedTierAsEstimate()
    {
        var usage = FinancialTestData.CreateUsage() with { ActualProcessingTier = null };

        var result = CreateCalculator().Calculate(usage);

        Assert.Equal(UsageCostStatus.Estimated, result.Status);
        Assert.Equal(0.0071m, result.TotalCost);
        Assert.Contains("processing tier", result.Reason);
        Assert.Equal(ProcessingTiers.Standard, result.PricingProcessingTier);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("Standard", "Unsupported:ConflictingResponseTiers")]
    [InlineData("Fast", "Unsupported:provider-tier")]
    public void MissingOrUnsupportedTierIsNotPriced(
        string? requested,
        string? actual)
    {
        var usage = FinancialTestData.CreateUsage() with
        {
            RequestedProcessingTier = requested,
            ActualProcessingTier = actual
        };

        var result = CreateCalculator().Calculate(usage);
        var expectedStatus = requested is null && actual is null
            ? UsageCostStatus.IncompleteUsage
            : UsageCostStatus.UnsupportedPricing;

        Assert.Equal(expectedStatus, result.Status);
        Assert.Null(result.TotalCost);
        Assert.Equal(requested, result.RequestedProcessingTier);
        Assert.Equal(actual, result.ActualProcessingTier);
        Assert.Null(result.PricingProcessingTier);
    }

    [Fact]
    public void MismatchedActualTierPricesAtActualRateAndEstimates()
    {
        var standard = FinancialTestData.CreatePricing();
        var fast = FinancialTestData.CreatePricing(inputRate: 5m) with
        {
            ProcessingTier = ProcessingTiers.Fast
        };
        var usage = FinancialTestData.CreateUsage(cached: 0) with
        {
            RequestedProcessingTier = ProcessingTiers.Fast,
            ActualProcessingTier = ProcessingTiers.Standard
        };

        var result = CreateCalculator(standard, fast).Calculate(usage);

        Assert.Equal(UsageCostStatus.Estimated, result.Status);
        Assert.Equal(standard.PricingId, result.PricingId);
        Assert.Equal(0.0075m, result.TotalCost);
        Assert.Contains("differs", result.Reason);
    }

    [Fact]
    public void PricingRangeExceededIsUnsupported()
    {
        var pricing = FinancialTestData.CreatePricing() with
        {
            MaximumSupportedInputTokens = 999
        };

        var result = CreateCalculator(pricing).Calculate(
            FinancialTestData.CreateUsage());

        Assert.Equal(UsageCostStatus.UnsupportedPricing, result.Status);
        Assert.Equal(pricing.PricingId, result.PricingId);
        Assert.Null(result.TotalCost);
        Assert.Equal(
            "Input tokens exceed the supported pricing range.",
            result.Reason);
    }

    [Fact]
    public void AdditionalBillingReconciliationMakesResultEstimated()
    {
        var pricing = FinancialTestData.CreatePricing() with
        {
            RequiresAdditionalBillingReconciliation = true
        };

        var result = CreateCalculator(pricing).Calculate(
            FinancialTestData.CreateUsage());

        Assert.Equal(UsageCostStatus.Estimated, result.Status);
        Assert.Equal(0.0071m, result.TotalCost);
        Assert.Contains(
            "Additional provider billing dimensions may apply",
            result.Reason);
    }

    [Fact]
    public void FIN_CALC_001_CalculatesExactCost()
    {
        var calculator = CreateCalculator();
        var usage = FinancialTestData.CreateUsage();

        var result = calculator.Calculate(usage);

        Assert.Equal(UsageCostStatus.Estimated, result.Status);
        Assert.Contains("Legacy context-free token pricing is an estimate", result.Reason);
        Assert.Equal(0.002m, result.InputCost);
        Assert.Equal(0.0001m, result.CachedInputCost);
        Assert.Equal(0.005m, result.OutputCost);
        Assert.Equal(0.0071m, result.TotalCost);
        Assert.Equal("USD", result.Currency);
    }

    [Fact]
    public void FIN_CALC_002_NoCachedTokens()
    {
        var result = CreateCalculator().Calculate(
            FinancialTestData.CreateUsage(cached: 0));

        Assert.Equal(0.0025m, result.InputCost);
        Assert.Equal(0m, result.CachedInputCost);
        Assert.Equal(0.0075m, result.TotalCost);
    }

    [Fact]
    public void FIN_CALC_003_AllInputCached()
    {
        var result = CreateCalculator().Calculate(
            FinancialTestData.CreateUsage(cached: 1000));

        Assert.Equal(0m, result.InputCost);
        Assert.Equal(0.0005m, result.CachedInputCost);
        Assert.Equal(0.0055m, result.TotalCost);
    }

    [Fact]
    public void FIN_CALC_004_ZeroUsageCostsZero()
    {
        var usage = FinancialTestData.CreateUsage(
            input: 0,
            output: 0,
            total: 0,
            cached: 0);

        var result = CreateCalculator().Calculate(usage);

        Assert.Equal(UsageCostStatus.Estimated, result.Status);
        Assert.Equal(0m, result.TotalCost);
    }

    [Theory]
    [InlineData(null, 500L)]
    [InlineData(1000L, null)]
    [InlineData(null, null)]
    public void FIN_CALC_005_MissingUsageIsUnknown(
        long? input,
        long? output)
    {
        var usage = FinancialTestData.CreateUsage(
            input: input,
            output: output,
            total: null,
            cached: null);

        var result = CreateCalculator().Calculate(usage);

        Assert.Equal(UsageCostStatus.IncompleteUsage, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Fact]
    public void FIN_CALC_006_UnknownModelHasNoCost()
    {
        var usage = FinancialTestData.CreateUsage(
            actualModel: "unknown-model");

        var result = CreateCalculator().Calculate(usage);

        Assert.Equal(UsageCostStatus.MissingPricing, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Fact]
    public void FIN_CALC_007_ActualModelTakesPrecedence()
    {
        var requested = FinancialTestData.CreatePricing(
            model: "requested-model",
            inputRate: 2m);
        var actual = FinancialTestData.CreatePricing(
            model: "actual-model",
            inputRate: 4m);
        var calculator = CreateCalculator(requested, actual);
        var usage = FinancialTestData.CreateUsage(
            requestedModel: "requested-model",
            actualModel: "actual-model",
            cached: 0);

        var result = calculator.Calculate(usage);

        Assert.Equal("actual-model", result.Model);
        Assert.Equal(actual.PricingId, result.PricingId);
        Assert.Equal(0.009m, result.TotalCost);
    }

    [Fact]
    public void FIN_CALC_008_RequestedModelFallback()
    {
        var usage = FinancialTestData.CreateUsage(actualModel: null);

        var result = CreateCalculator().Calculate(usage);

        Assert.Equal(UsageCostStatus.Estimated, result.Status);
        Assert.Equal(usage.RequestedModel, result.Model);
        Assert.Equal(0.0071m, result.TotalCost);
        Assert.NotNull(result.Reason);
    }

    [Fact]
    public void FIN_CALC_009_UnknownCachedCountEstimated()
    {
        var usage = FinancialTestData.CreateUsage(cached: null);

        var result = CreateCalculator().Calculate(usage);

        Assert.Equal(UsageCostStatus.Estimated, result.Status);
        Assert.Equal(0.0075m, result.TotalCost);
        Assert.Contains("Cached input count unknown", result.Reason);
    }

    [Theory]
    [InlineData(1000L, -1L, 0L)]
    [InlineData(-1L, 500L, 0L)]
    [InlineData(1000L, 500L, 1001L)]
    [InlineData(1000L, 500L, -1L)]
    public void FIN_CALC_010_InvalidCountsRejected(
        long input,
        long output,
        long cached)
    {
        var usage = FinancialTestData.CreateUsage(
            input: input,
            output: output,
            total: input + output,
            cached: cached);

        var result = CreateCalculator().Calculate(usage);

        Assert.Equal(UsageCostStatus.InvalidUsage, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Fact]
    public void FIN_CALC_011_InconsistentTotalRejected()
    {
        var result = CreateCalculator().Calculate(
            FinancialTestData.CreateUsage(total: 9999));

        Assert.Equal(UsageCostStatus.InvalidUsage, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Fact]
    public void FIN_CALC_012_MissingCachedRate()
    {
        var price = FinancialTestData.CreatePricing(cachedRate: null);
        var result = CreateCalculator(price).Calculate(
            FinancialTestData.CreateUsage());

        Assert.Equal(UsageCostStatus.UnsupportedPricing, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Fact]
    public void FIN_CALC_013_PreservesCorrelation()
    {
        var price = FinancialTestData.CreatePricing();
        var usage = FinancialTestData.CreateUsage();
        var result = CreateCalculator(price).Calculate(usage);

        Assert.Equal(usage.RequestId, result.RequestId);
        Assert.Equal(usage.ExecutionId, result.ExecutionId);
        Assert.Equal(usage.AssignmentId, result.AssignmentId);
        Assert.Equal(usage.AgentName, result.AgentName);
        Assert.Equal(usage.Provider, result.Provider);
        Assert.Equal(price.PricingId, result.PricingId);
    }

    [Fact]
    public void FIN_CALC_014_PreservesSubCentPrecision()
    {
        var usage = FinancialTestData.CreateUsage(
            input: 1,
            output: 1,
            total: 2,
            cached: 0);

        var result = CreateCalculator().Calculate(usage);

        Assert.Equal(0.0000125m, result.TotalCost);
    }

    [Fact]
    public void FIN_CALC_015_UsesHistoricalPrice()
    {
        var original = FinancialTestData.CreatePricing();
        var updated = FinancialTestData.CreatePricing(
            inputRate: 5m,
            effectiveFrom: original.EffectiveFrom.AddMonths(6));
        var calculator = CreateCalculator(original, updated);
        var usage = FinancialTestData.CreateUsage();

        var result = calculator.Calculate(usage);

        Assert.Equal(original.PricingId, result.PricingId);
        Assert.Equal(0.0071m, result.TotalCost);
    }

    [Theory]
    [InlineData(UsageExecutionStatus.Failed)]
    [InlineData(UsageExecutionStatus.Cancelled)]
    [InlineData(UsageExecutionStatus.Incomplete)]
    public void FIN_CALC_016_NonCompletedUsagePriced(
        UsageExecutionStatus status)
    {
        var usage = FinancialTestData.CreateUsage() with
        {
            Status = status
        };

        var result = CreateCalculator().Calculate(usage);

        Assert.Equal(UsageCostStatus.Estimated, result.Status);
        Assert.Equal(0.0071m, result.TotalCost);
    }

    [Fact]
    public void FIN_CALC_017_UnsupportedCurrency()
    {
        var price = FinancialTestData.CreatePricing() with
        {
            Currency = "EUR"
        };
        var result = CreateCalculator(price).Calculate(
            FinancialTestData.CreateUsage());

        Assert.Equal(UsageCostStatus.UnsupportedPricing, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Fact]
    public void FIN_CALC_018_MissingTotalDoesNotBlockCost()
    {
        var usage = FinancialTestData.CreateUsage(total: null);

        var result = CreateCalculator().Calculate(usage);

        Assert.Equal(UsageCostStatus.Estimated, result.Status);
        Assert.Equal(0.0071m, result.TotalCost);
    }

    [Fact]
    public void FIN_CALC_019_EmptyPricingCatalog()
    {
        var calculator = new UsageCostCalculator(
            new InMemoryModelPricingCatalog([]));

        var result = calculator.Calculate(
            FinancialTestData.CreateUsage());

        Assert.Equal(UsageCostStatus.MissingPricing, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Fact]
    public void FIN_CALC_020_RepeatedCalculationSameCost()
    {
        var calculator = CreateCalculator();
        var usage = FinancialTestData.CreateUsage();

        var first = calculator.Calculate(usage);
        var second = calculator.Calculate(usage);

        Assert.Equal(first.TotalCost, second.TotalCost);
        Assert.Equal(first.Status, second.Status);
        Assert.Equal(first.PricingId, second.PricingId);
    }
}
