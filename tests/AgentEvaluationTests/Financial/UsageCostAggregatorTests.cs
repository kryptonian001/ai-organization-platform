using Organization.Application.Services.Financial;
using Organization.Contracts.Financial;
using Xunit;

namespace AgentEvaluationTests.Financial;

public sealed class UsageCostAggregatorTests
{
    private readonly UsageCostAggregator _aggregator =
        new(FinancialCostTestData.CreateCalculator());

    private readonly Guid _executionId =
        Guid.NewGuid();

    private UsageCostRecord CreateCost(
        decimal? amount,
        UsageCostStatus status = UsageCostStatus.Calculated,
        string? currency = "USD")
    {
        var hasAmount = status is UsageCostStatus.Calculated or UsageCostStatus.KnownZero or UsageCostStatus.Estimated;
        return new UsageCostRecord(
            RequestId: Guid.NewGuid(),
            ExecutionId: _executionId,
            AssignmentId: null,
            AgentName: "CTO",
            Provider: "Mock",
            Model: "test-model",
            PricingId: Guid.NewGuid(),
            Currency: currency,
            InputCost: hasAmount ? amount : null,
            CachedInputCost: hasAmount ? 0m : null,
            OutputCost: hasAmount ? 0m : null,
            TotalCost: hasAmount ? amount : null,
            Status: status,
            Reason: null,
            CalculatedAt: DateTimeOffset.UtcNow,
            RequestedProcessingTier: "Standard",
            ActualProcessingTier: "Standard",
            PricingProcessingTier: "Standard",
            RequestedModel: "test-model",
            PricingRegion: "Global",
            BillingProfile: "StandardTextTokens",
            RequestOccurredAt: new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero),
            CacheWriteCost: hasAmount ? 0m : null,
            BillingEvidence: status is UsageCostStatus.Calculated or UsageCostStatus.KnownZero
                ? CreateEvidence()
                : null);
    }

    private static Organization.Contracts.Usage.BillingMetadataEvidence CreateEvidence() =>
        new(
            new(1000, Organization.Contracts.Usage.BillingEvidenceStatus.Available,
                Organization.Contracts.Usage.BillingEvidenceSource.MicrosoftExtensionsAi),
            new(500, Organization.Contracts.Usage.BillingEvidenceStatus.Available,
                Organization.Contracts.Usage.BillingEvidenceSource.MicrosoftExtensionsAi),
            new(1500, Organization.Contracts.Usage.BillingEvidenceStatus.Available,
                Organization.Contracts.Usage.BillingEvidenceSource.MicrosoftExtensionsAi),
            new(200, Organization.Contracts.Usage.BillingEvidenceStatus.Available,
                Organization.Contracts.Usage.BillingEvidenceSource.MicrosoftExtensionsAi),
            new(0, Organization.Contracts.Usage.BillingEvidenceStatus.Available,
                Organization.Contracts.Usage.BillingEvidenceSource.VerifiedRawProviderResponse),
            null,
            Organization.Contracts.Usage.BillingEvidenceStatus.Available,
            Organization.Contracts.Usage.BillingEvidenceStatus.Unavailable,
            null,
            null,
            true,
            Organization.Contracts.Usage.BillingEvidenceSource.MicrosoftExtensionsAi);

    [Fact]
    public void FIN_AGG_001_AllCalculated()
    {
        var result = _aggregator.Aggregate(
            _executionId,
            [CreateCost(0.002m), CreateCost(0.003m)]);

        Assert.Equal(2, result.RequestCount);
        Assert.Equal(0, result.CalculatedRequestCount);
        Assert.Equal(2, result.UnknownCostRequestCount);
        Assert.Null(result.CalculatedSubtotal);
        Assert.Null(result.ReportedCostSubtotal);
        Assert.Null(result.EstimatedSubtotal);
        Assert.False(result.AllRequestsPriced);
        Assert.False(result.AllRequestsCalculated);
        Assert.Equal("USD", result.Currency);
    }

    [Fact]
    public void FIN_AGG_002_CalculatedAndEstimated()
    {
        var result = _aggregator.Aggregate(
            _executionId,
            [
                CreateCost(0.002m),
                CreateCost(
                    0.004m,
                    UsageCostStatus.Estimated)
            ]);

        Assert.Null(result.CalculatedSubtotal);
        Assert.Equal(0.004m, result.EstimatedSubtotal);
        Assert.Null(result.ReportedCostSubtotal);
        Assert.Equal(1, result.UnknownCostRequestCount);
        Assert.Equal(1, result.EstimatedRequestCount);
        Assert.False(result.AllRequestsPriced);
        Assert.False(result.AllRequestsCalculated);
    }

    [Fact]
    public void FIN_AGG_003_MixedKnownAndUnknown()
    {
        var result = _aggregator.Aggregate(
            _executionId,
            [
                CreateCost(0.002m),
                CreateCost(
                    null,
                    UsageCostStatus.MissingPricing,
                    null)
            ]);

        Assert.Equal(2, result.UnknownCostRequestCount);
        Assert.Null(result.ReportedCostSubtotal);
        Assert.False(result.AllRequestsPriced);
        Assert.False(result.AllRequestsCalculated);
    }

    [Fact]
    public void FIN_AGG_004_AllUnknown()
    {
        var result = _aggregator.Aggregate(
            _executionId,
            [
                CreateCost(
                    null,
                    UsageCostStatus.MissingPricing,
                    null),
                CreateCost(
                    null,
                    UsageCostStatus.IncompleteUsage,
                    null)
            ]);

        Assert.Equal(2, result.UnknownCostRequestCount);
        Assert.Null(result.ReportedCostSubtotal);
        Assert.Null(result.CalculatedSubtotal);
        Assert.Null(result.EstimatedSubtotal);
        Assert.Null(result.Currency);
        Assert.False(result.AllRequestsPriced);
    }

    [Fact]
    public void FIN_AGG_005_ExplicitZeroPreserved()
    {
        var result = _aggregator.Aggregate(
            _executionId,
            [CreateCost(0m, UsageCostStatus.KnownZero)]);

        Assert.Null(result.ReportedCostSubtotal);
        Assert.Null(result.CalculatedSubtotal);
        Assert.Equal(0, result.CalculatedRequestCount);
        Assert.Equal(1, result.UnknownCostRequestCount);
        Assert.False(result.AllRequestsCalculated);
        Assert.Equal("USD", result.Currency);
    }

    [Fact]
    public void FIN_AGG_006_DuplicateRequestRejected()
    {
        var record = CreateCost(0.002m);

        var result = _aggregator.Aggregate(_executionId, [record, record]);

        Assert.Equal(1, result.RequestCount);
        Assert.Equal(1, result.UnknownCostRequestCount);
        Assert.Null(result.ReportedCostSubtotal);
    }

    [Fact]
    public void FIN_AGG_007_MultipleCurrenciesRejected()
    {
        Assert.Throws<InvalidOperationException>(
            () => _aggregator.Aggregate(
                _executionId,
                [
                    CreateCost(0.002m),
                    CreateCost(0.003m, currency: "EUR")
                ]));
    }

    [Fact]
    public void FIN_AGG_008_ExecutionMismatchRejected()
    {
        var record = CreateCost(0.002m) with
        {
            ExecutionId = Guid.NewGuid()
        };

        Assert.Throws<InvalidOperationException>(
            () => _aggregator.Aggregate(
                _executionId,
                [record]));
    }

    [Fact]
    public void FIN_AGG_009_EmptyCollection()
    {
        var result = _aggregator.Aggregate(
            _executionId,
            []);

        Assert.Equal(0, result.RequestCount);
        Assert.Null(result.ReportedCostSubtotal);
        Assert.Null(result.Currency);
        Assert.False(result.AllRequestsPriced);
        Assert.False(result.AllRequestsCalculated);
    }

    [Fact]
    public void FIN_AGG_010_NegativeCostRejected()
    {
        var result = _aggregator.Aggregate(_executionId, [CreateCost(-0.002m)]);

        Assert.Equal(1, result.UnknownCostRequestCount);
        Assert.Equal(UsageCostStatus.InvalidUsage, Assert.Single(result.Costs).Status);
        Assert.Null(result.Costs.Single().TotalCost);
    }

    [Fact]
    public void FIN_AGG_011_InconsistentStatusRejected()
    {
        var result = _aggregator.Aggregate(
            _executionId,
            [CreateCost(null, UsageCostStatus.Calculated)]);

        Assert.Equal(UsageCostStatus.InvalidUsage, Assert.Single(result.Costs).Status);
        Assert.Null(result.Costs.Single().TotalCost);
    }

    [Fact]
    public void FIN_AGG_012_UnknownStatusWithAmountRejected()
    {
        var contradictory = CreateCost(0.002m) with { Status = UsageCostStatus.MissingPricing };
        var result = _aggregator.Aggregate(_executionId, [contradictory]);

        Assert.Equal(UsageCostStatus.InvalidUsage, Assert.Single(result.Costs).Status);
        Assert.Null(result.Costs.Single().TotalCost);
    }

    [Fact]
    public void FIN_AGG_013_MissingCurrencyRejected()
    {
        var result = _aggregator.Aggregate(_executionId, [CreateCost(0.002m, currency: null)]);

        Assert.Equal(UsageCostStatus.InvalidUsage, Assert.Single(result.Costs).Status);
        Assert.Null(result.Costs.Single().TotalCost);
    }

    [Fact]
    public void FIN_AGG_014_CurrencyCaseNormalized()
    {
        var result = _aggregator.Aggregate(
            _executionId,
            [
                CreateCost(0.002m, currency: "usd"),
                CreateCost(0.003m, currency: "USD")
            ]);

        Assert.Equal("USD", result.Currency);
        Assert.Equal(2, result.UnknownCostRequestCount);
        Assert.Null(result.ReportedCostSubtotal);
    }
}