using Organization.Application.Services.Financial;
using Organization.Contracts.Financial;
using Xunit;

namespace AgentEvaluationTests.Financial;

public sealed class UsageCostAggregatorTests
{
    private readonly UsageCostAggregator _aggregator =
        new();

    private readonly Guid _executionId =
        Guid.NewGuid();

    private UsageCostRecord CreateCost(
        decimal? amount,
        UsageCostStatus status =
            UsageCostStatus.Calculated,
        string? currency = "USD")
    {
        return new UsageCostRecord(
            RequestId: Guid.NewGuid(),
            ExecutionId: _executionId,
            AssignmentId: null,
            AgentName: "CTO",
            Provider: "Mock",
            Model: "test-model",
            PricingId: Guid.NewGuid(),
            Currency: currency,
            InputCost: amount,
            CachedInputCost: null,
            OutputCost: null,
            TotalCost: amount,
            Status: status,
            Reason: null,
            CalculatedAt: DateTimeOffset.UtcNow);
    }

    [Fact]
    public void FIN_AGG_001_AllCalculated()
    {
        var result = _aggregator.Aggregate(
            _executionId,
            [CreateCost(0.002m), CreateCost(0.003m)]);

        Assert.Equal(2, result.RequestCount);
        Assert.Equal(2, result.CalculatedRequestCount);
        Assert.Equal(0.005m, result.CalculatedSubtotal);
        Assert.Equal(0.005m, result.ReportedCostSubtotal);
        Assert.Null(result.EstimatedSubtotal);
        Assert.True(result.AllRequestsPriced);
        Assert.True(result.AllRequestsCalculated);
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

        Assert.Equal(0.002m, result.CalculatedSubtotal);
        Assert.Equal(0.004m, result.EstimatedSubtotal);
        Assert.Equal(0.006m, result.ReportedCostSubtotal);
        Assert.Equal(1, result.EstimatedRequestCount);
        Assert.True(result.AllRequestsPriced);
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

        Assert.Equal(1, result.UnknownCostRequestCount);
        Assert.Equal(0.002m, result.ReportedCostSubtotal);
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
            [CreateCost(0m)]);

        Assert.Equal(0m, result.ReportedCostSubtotal);
        Assert.Equal(0m, result.CalculatedSubtotal);
        Assert.True(result.AllRequestsCalculated);
        Assert.Equal("USD", result.Currency);
    }

    [Fact]
    public void FIN_AGG_006_DuplicateRequestRejected()
    {
        var record = CreateCost(0.002m);

        Assert.Throws<InvalidOperationException>(
            () => _aggregator.Aggregate(
                _executionId,
                [record, record]));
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
        Assert.Throws<InvalidOperationException>(
            () => _aggregator.Aggregate(
                _executionId,
                [CreateCost(-0.002m)]));
    }

    [Fact]
    public void FIN_AGG_011_InconsistentStatusRejected()
    {
        Assert.Throws<InvalidOperationException>(
            () => _aggregator.Aggregate(
                _executionId,
                [
                    CreateCost(
                        null,
                        UsageCostStatus.Calculated)
                ]));
    }

    [Fact]
    public void FIN_AGG_012_UnknownStatusWithAmountRejected()
    {
        Assert.Throws<InvalidOperationException>(
            () => _aggregator.Aggregate(
                _executionId,
                [
                    CreateCost(
                        0.002m,
                        UsageCostStatus.MissingPricing)
                ]));
    }

    [Fact]
    public void FIN_AGG_013_MissingCurrencyRejected()
    {
        Assert.Throws<InvalidOperationException>(
            () => _aggregator.Aggregate(
                _executionId,
                [CreateCost(0.002m, currency: null)]));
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
        Assert.Equal(0.005m, result.ReportedCostSubtotal);
    }
}