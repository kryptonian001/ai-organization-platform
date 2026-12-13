using System.Collections.Concurrent;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Usage;
using Organization.Application.Services.Financial;
using Organization.Contracts.Financial;
using Organization.Infrastructure.Usage;
using Xunit;

namespace AgentEvaluationTests.Financial;

public sealed class UsageCostAggregationTests
{
    private static readonly DateTimeOffset Start =
        new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset End = Start.AddDays(2);

    private readonly IUsageCostAggregator _aggregator = new UsageCostAggregator();

    [Fact]
    public void COST_079_Through_COST_083_FinancialRecorderUsesOneIdentityAndRetainsUnknownRecords()
    {
        var recorder = new InMemoryUsageRecorder();
        var cost = CreateCost(UsageCostStatus.Unknown, null);

        Assert.Equal(FinancialRecordDisposition.Added, recorder.RecordFinancial(cost));
        Assert.Equal(FinancialRecordDisposition.IdenticalDuplicate,
            recorder.RecordFinancial(cost with { CalculatedAt = End }));

        var conflict = cost with { Reason = "different evidence" };
        Assert.Equal(FinancialRecordDisposition.ConflictingDuplicate, recorder.RecordFinancial(conflict));
        Assert.Single(recorder.GetFinancialRecords());
        Assert.Null(recorder.GetFinancialRecords().Single().TotalCost);
    }

    [Fact]
    public void COST_082_ConcurrentIdenticalSubmissionsAreRecordedOnce()
    {
        var recorder = new InMemoryUsageRecorder();
        var cost = CreateCost(UsageCostStatus.Calculated, 0.001m);
        var results = new ConcurrentBag<FinancialRecordDisposition>();

        Parallel.For(0, 64, _ => results.Add(recorder.RecordFinancial(cost)));

        Assert.Single(recorder.GetFinancialRecords());
        Assert.Single(results, result => result == FinancialRecordDisposition.Added);
        Assert.Equal(63, results.Count(result => result == FinancialRecordDisposition.IdenticalDuplicate));
    }

    [Fact]
    public void COST_084_Through_COST_090_OrganizationalDimensionsFilterRecords()
    {
        var first = CreateCost(UsageCostStatus.Calculated, 0.002m) with
        {
            OrganizationIdentity = "org-a",
            EmployeeIdentity = "CTO",
            ExecutionId = Guid.Parse("10000000-0000-0000-0000-000000000001"),
            AssignmentId = Guid.Parse("20000000-0000-0000-0000-000000000001"),
            Provider = "OpenAI",
            Model = "reported-model",
            ActualProcessingTier = "Standard"
        };
        var second = CreateCost(UsageCostStatus.Calculated, 0.003m) with
        {
            OrganizationIdentity = "org-b",
            EmployeeIdentity = "SRE",
            Provider = "Other"
        };

        var result = _aggregator.Aggregate(new UsageCostAggregationQuery(
            organizationIdentity: "org-a",
            employeeIdentity: "CTO",
            executionId: first.ExecutionId,
            assignmentId: first.AssignmentId,
            provider: "OpenAI",
            reportedModel: "reported-model",
            processingTier: "Standard"), [first, second]);

        Assert.Equal(1, result.TotalUniqueRequestCount);
        Assert.Equal("CTO", result.Records.Single().EmployeeIdentity);
        Assert.Equal("reported-model", result.Records.Single().Model);
    }

    [Fact]
    public void COST_091_DifferentCurrenciesAreKeptInSeparateSubtotals()
    {
        var usd = CreateCost(UsageCostStatus.Calculated, 0.002m, "USD");
        var eur = CreateCost(UsageCostStatus.Calculated, 0.003m, "EUR");

        var result = _aggregator.Aggregate(new UsageCostAggregationQuery(), [usd, eur]);

        Assert.Equal(2, result.CurrencyTotals.Count);
        Assert.Equal(0.002m, Assert.Single(result.CurrencyTotals, x => x.Currency == "USD").CalculatedSubtotal);
        Assert.Equal(0.003m, Assert.Single(result.CurrencyTotals, x => x.Currency == "EUR").CalculatedSubtotal);
    }

    [Fact]
    public void COST_092_TimeRangeUsesInclusiveStartAndExclusiveEnd()
    {
        var atStart = CreateCost(UsageCostStatus.Calculated, 0.001m) with { RequestOccurredAt = Start };
        var beforeEnd = CreateCost(UsageCostStatus.Calculated, 0.002m) with { RequestOccurredAt = End.AddTicks(-1) };
        var atEnd = CreateCost(UsageCostStatus.Calculated, 0.004m) with { RequestOccurredAt = End };

        var result = _aggregator.Aggregate(new UsageCostAggregationQuery(Start, End), [atStart, beforeEnd, atEnd]);

        Assert.Equal(2, result.TotalUniqueRequestCount);
        Assert.Equal(0.003m, Assert.Single(result.CurrencyTotals).CalculatedSubtotal);
    }

    [Fact]
    public void COST_093_EmptyAggregateHasNoMonetarySubtotalAndNoExposure()
    {
        var result = _aggregator.Aggregate(new UsageCostAggregationQuery(), []);

        Assert.Equal(0, result.TotalUniqueRequestCount);
        Assert.Empty(result.CurrencyTotals);
        Assert.True(result.CompleteFinancialExposureKnown);
    }

    [Fact]
    public void COST_094_KnownZeroAggregateIsDistinctFromUnknown()
    {
        var result = _aggregator.Aggregate(new UsageCostAggregationQuery(),
            [CreateCost(UsageCostStatus.KnownZero, 0m)]);

        var currency = Assert.Single(result.CurrencyTotals);
        Assert.Equal(1, result.KnownZeroRequestCount);
        Assert.Equal(0m, currency.CalculatedSubtotal);
        Assert.True(result.CompleteFinancialExposureKnown);
    }

    [Fact]
    public void COST_095_Through_COST_096_UnknownExposureDoesNotBecomeACompleteSubtotal()
    {
        var costs = new[]
        {
            CreateCost(UsageCostStatus.Calculated, 0.001565m),
            CreateCost(UsageCostStatus.Calculated, 0.072m),
            CreateCost(UsageCostStatus.Unknown, null)
        };

        var result = _aggregator.Aggregate(new UsageCostAggregationQuery(), costs);

        Assert.Equal(3, result.TotalUniqueRequestCount);
        Assert.Equal(2, result.CalculatedRequestCount);
        Assert.Equal(1, result.UnknownRequestCount);
        Assert.Equal(0.073565m, Assert.Single(result.CurrencyTotals, x => x.Currency == "USD").CalculatedSubtotal);
        Assert.False(result.CompleteFinancialExposureKnown);
    }

    [Fact]
    public void COST_097_Through_COST_098_InvalidUnsupportedAndUnauthorizedRemainObservable()
    {
        var costs = new[]
        {
            CreateCost(UsageCostStatus.InvalidUsage, null),
            CreateCost(UsageCostStatus.UnsupportedBillingEvidence, null),
            CreateCost(UsageCostStatus.UnauthorizedPricing, null)
        };

        var result = _aggregator.Aggregate(new UsageCostAggregationQuery(), costs);

        Assert.Equal(1, result.InvalidRequestCount);
        Assert.Equal(1, result.UnsupportedRequestCount);
        Assert.Equal(1, result.UnauthorizedRequestCount);
        Assert.Equal(3, result.TotalUniqueRequestCount);
        Assert.False(result.CompleteFinancialExposureKnown);
    }

    [Fact]
    public void COST_099_EstimatedAmountIsNotMixedWithCalculatedSubtotal()
    {
        var result = _aggregator.Aggregate(new UsageCostAggregationQuery(),
        [
            CreateCost(UsageCostStatus.Calculated, 0.002m),
            CreateCost(UsageCostStatus.Estimated, 0.01m)
        ]);

        var currency = Assert.Single(result.CurrencyTotals);
        Assert.Equal(0.002m, currency.CalculatedSubtotal);
        Assert.Equal(0.01m, currency.EstimatedSubtotal);
        Assert.Equal(1, result.EstimatedRequestCount);
        Assert.False(result.CompleteFinancialExposureKnown);
    }

    [Fact]
    public void COST_100_UnassignedAndContextFreeRecordsRemainInUnfilteredAggregate()
    {
        var record = CreateCost(UsageCostStatus.Unknown, null) with
        {
            ExecutionId = null,
            AssignmentId = null,
            OrganizationIdentity = null,
            EmployeeIdentity = null
        };

        var result = _aggregator.Aggregate(new UsageCostAggregationQuery(), [record]);

        Assert.Equal(1, result.TotalUniqueRequestCount);
        Assert.Null(result.Records.Single().ExecutionId);
        Assert.Null(result.Records.Single().AssignmentId);
        Assert.Null(result.Records.Single().EmployeeIdentity);
    }

    [Fact]
    public void ConflictingDuplicateInAggregateIsObservable()
    {
        var record = CreateCost(UsageCostStatus.Calculated, 0.001m);

        Assert.Throws<InvalidOperationException>(() => _aggregator.Aggregate(
            new UsageCostAggregationQuery(), [record, record with { TotalCost = 0.002m }]));
    }

    private static UsageCostRecord CreateCost(
        UsageCostStatus status,
        decimal? amount,
        string? currency = "USD") =>
        new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "CTO",
            "OpenAI",
            "reported-model",
            Guid.NewGuid(),
            currency,
            amount,
            0m,
            amount,
            amount,
            status,
            status == UsageCostStatus.Unknown ? "Unknown exposure" : null,
            Start,
            "Standard",
            "Standard",
            "Standard",
            "requested-model",
            "org-a",
            "CTO",
            "Global",
            "StandardTextTokens",
            "provider-request",
            "provider-completion",
            Start);
}
