using System.Collections.Concurrent;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Usage;
using Organization.Application.Services.Financial;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;
using Organization.Infrastructure.Usage;
using Xunit;

namespace AgentEvaluationTests.Financial;

public sealed class UsageCostAggregationTests
{
    private static readonly DateTimeOffset Start =
        new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset End = Start.AddDays(2);

    private readonly IActualUsageCostCalculator _actualCostCalculator;
    private readonly IUsageCostAggregator _aggregator;

    public UsageCostAggregationTests()
    {
        _actualCostCalculator = FinancialCostTestData.CreateCalculator();
        _aggregator = new UsageCostAggregator(_actualCostCalculator);
    }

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
    public void ConcurrentConflictsRemainObservableAndPreserveTheOriginal()
    {
        var recorder = new InMemoryUsageRecorder();
        var first = CreateCost(UsageCostStatus.Unknown, null);
        var second = first with { Reason = "Different limitation" };
        var results = new ConcurrentBag<FinancialRecordDisposition>();

        Parallel.For(0, 64, index =>
            results.Add(recorder.RecordFinancial(index % 2 == 0 ? first : second)));

        var snapshot = recorder.GetFinancialSnapshot();
        Assert.Single(snapshot.Records);
        Assert.Contains(first.RequestId, snapshot.ConflictingRequestIds);
        Assert.Single(results, result => result == FinancialRecordDisposition.Added);
        Assert.Contains(FinancialRecordDisposition.ConflictingDuplicate, results);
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

    [Theory]
    [InlineData("organization")]
    [InlineData("employee")]
    [InlineData("execution")]
    [InlineData("assignment")]
    [InlineData("provider")]
    [InlineData("reported-model")]
    [InlineData("processing-tier")]
    public void COST_084_Through_COST_090_EachDimensionFiltersIndependently(string dimension)
    {
        var first = CreateCost(UsageCostStatus.Calculated, 0.002m);
        var second = first with { RequestId = Guid.NewGuid() };
        var query = dimension switch
        {
            "organization" => new UsageCostAggregationQuery(organizationIdentity: first.OrganizationIdentity),
            "employee" => new UsageCostAggregationQuery(employeeIdentity: first.EmployeeIdentity),
            "execution" => new UsageCostAggregationQuery(executionId: first.ExecutionId),
            "assignment" => new UsageCostAggregationQuery(assignmentId: first.AssignmentId),
            "provider" => new UsageCostAggregationQuery(provider: first.Provider),
            "reported-model" => new UsageCostAggregationQuery(reportedModel: first.Model),
            _ => new UsageCostAggregationQuery(processingTier: first.ActualProcessingTier)
        };
        second = dimension switch
        {
            "organization" => second with { OrganizationIdentity = "other-org" },
            "employee" => second with { EmployeeIdentity = "other-employee" },
            "execution" => second with { ExecutionId = Guid.NewGuid() },
            "assignment" => second with { AssignmentId = Guid.NewGuid() },
            "provider" => second with { Provider = "Other" },
            "reported-model" => second with { Model = "other-model" },
            _ => second with { ActualProcessingTier = "OtherTier" }
        };

        var result = _aggregator.Aggregate(query, [first, second]);

        Assert.Equal(1, result.TotalUniqueRequestCount);
        Assert.Equal(first.RequestId, Assert.Single(result.Records).RequestId);
    }

    [Fact]
    public void COST_091_DifferentCurrenciesAreKeptInSeparateSubtotals()
    {
        var usd = CreateCost(UsageCostStatus.Calculated, 0.002m, "USD");
        var eur = usd with { RequestId = Guid.NewGuid(), Currency = "EUR", TotalCost = 0.003m, InputCost = 0.003m };

        var result = _aggregator.Aggregate(new UsageCostAggregationQuery(), [usd, eur]);

        Assert.Equal(2, result.CurrencyTotals.Count);
        Assert.Equal(1, Assert.Single(result.CurrencyTotals, x => x.Currency == "USD").UnknownRequestCount);
        Assert.Equal(1, Assert.Single(result.CurrencyTotals, x => x.Currency == "EUR").UnknownRequestCount);
        Assert.Null(Assert.Single(result.CurrencyTotals, x => x.Currency == "USD").CalculatedSubtotal);
        Assert.Null(Assert.Single(result.CurrencyTotals, x => x.Currency == "EUR").CalculatedSubtotal);
    }

    [Fact]
    public void COST_092_TimeRangeUsesInclusiveStartAndExclusiveEnd()
    {
        var atStart = CreateCost(UsageCostStatus.Calculated, 0.001m) with { RequestOccurredAt = Start };
        var beforeEnd = CreateCost(UsageCostStatus.Calculated, 0.002m) with { RequestOccurredAt = End.AddTicks(-1) };
        var atEnd = CreateCost(UsageCostStatus.Calculated, 0.004m) with { RequestOccurredAt = End };

        var result = _aggregator.Aggregate(new UsageCostAggregationQuery(Start, End), [atStart, beforeEnd, atEnd]);

        Assert.Equal(2, result.TotalUniqueRequestCount);
        Assert.Equal(2, Assert.Single(result.CurrencyTotals).UnknownRequestCount);
        Assert.Null(Assert.Single(result.CurrencyTotals).CalculatedSubtotal);
    }

    [Fact]
    public void COST_093_EmptyAggregateHasNoMonetarySubtotalAndNoExposure()
    {
        var result = _aggregator.Aggregate(new UsageCostAggregationQuery(), []);

        Assert.Equal(0, result.TotalUniqueRequestCount);
        Assert.Empty(result.CurrencyTotals);
        Assert.False(result.CompleteFinancialExposureKnown);
    }

    [Fact]
    public void COST_094_KnownZeroAggregateIsDistinctFromUnknown()
    {
        var usage = FinancialCostTestData.CreateUsage(input: 0, output: 0, cached: 0);
        var cost = _actualCostCalculator.Calculate(usage, usage.CompletedAt);
        var result = _aggregator.Aggregate(new UsageCostAggregationQuery(), [usage], [cost]);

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
        Assert.Equal(0, result.CalculatedRequestCount);
        Assert.Equal(3, result.UnknownRequestCount);
        Assert.Null(Assert.Single(result.CurrencyTotals, x => x.Currency == "USD").CalculatedSubtotal);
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
        Assert.Null(currency.CalculatedSubtotal);
        Assert.Equal(0.01m, currency.EstimatedSubtotal);
        Assert.Equal(1, result.UnknownRequestCount);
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

        var result = _aggregator.Aggregate(
            new UsageCostAggregationQuery(), [record, record with { TotalCost = 0.002m }]);

        Assert.Equal(1, result.TotalUniqueRequestCount);
        Assert.Equal(1, result.InvalidRequestCount);
        Assert.False(result.CompleteFinancialExposureKnown);
        Assert.Null(Assert.Single(result.Records).TotalCost);
    }

    [Fact]
    public void EquivalentFinancialRecordsWithIndependentDictionariesAreIdenticalDuplicates()
    {
        var recorder = new InMemoryUsageRecorder();
        var first = CreateCost(UsageCostStatus.Unknown, null) with
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
            {
                [nameof(CacheWriteRetention.ThirtyMinutes)] = new(0, BillingEvidenceStatus.Available,
                    BillingEvidenceSource.VerifiedRawProviderResponse),
                [nameof(CacheWriteRetention.TwelveHours)] = new(0, BillingEvidenceStatus.Available,
                    BillingEvidenceSource.VerifiedRawProviderResponse)
            }
        };
        var second = first with
        {
            CalculatedAt = End,
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
            {
                [nameof(CacheWriteRetention.TwelveHours)] = new(0, BillingEvidenceStatus.Available,
                    BillingEvidenceSource.VerifiedRawProviderResponse),
                [nameof(CacheWriteRetention.ThirtyMinutes)] = new(0, BillingEvidenceStatus.Available,
                    BillingEvidenceSource.VerifiedRawProviderResponse)
            }
        };

        Assert.Equal(FinancialRecordDisposition.Added, recorder.RecordFinancial(first));
        Assert.Equal(FinancialRecordDisposition.IdenticalDuplicate, recorder.RecordFinancial(second));
        Assert.Single(recorder.GetFinancialRecords());
    }

    [Fact]
    public void DifferentAmountPricingSnapshotAndRetentionEvidenceAreConflictingDuplicates()
    {
        var recorder = new InMemoryUsageRecorder();
        var original = CreateCost(UsageCostStatus.Calculated, 0.001m);
        var conflicts = new[]
        {
            original with { InputCost = 0.002m, TotalCost = 0.002m },
            original with { PricingId = Guid.NewGuid() },
            original with
            {
                CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
                {
                    [nameof(CacheWriteRetention.ThirtyMinutes)] = new(
                        0, BillingEvidenceStatus.Available, BillingEvidenceSource.VerifiedRawProviderResponse)
                }
            }
        };

        Assert.Equal(FinancialRecordDisposition.Added, recorder.RecordFinancial(original));
        Assert.All(conflicts, conflict => Assert.Equal(
            FinancialRecordDisposition.ConflictingDuplicate, recorder.RecordFinancial(conflict)));
        Assert.Contains(original.RequestId, recorder.GetFinancialSnapshot().ConflictingRequestIds);
        Assert.Single(recorder.GetFinancialRecords());
    }

    [Fact]
    public void COST_R1_CoverageIncludesMissingFinancialRequestWithoutDroppingKnownSubtotal()
    {
        var usageA = FinancialCostTestData.CreateUsage(input: 800, output: 0, cached: 0);
        var usageB = FinancialCostTestData.CreateUsage(input: 1200, output: 0, cached: 0);
        var usageC = FinancialCostTestData.CreateUsage(input: 1500, output: 0, cached: 0);
        var requestA = _actualCostCalculator.Calculate(usageA, usageA.CompletedAt);
        var requestB = _actualCostCalculator.Calculate(usageB, usageB.CompletedAt);
        var usage = new[] { usageA, usageB, usageC };
        var costs = new[] { requestA, requestB };

        var result = _aggregator.Aggregate(new UsageCostAggregationQuery(), usage, costs);

        Assert.Equal(3, result.TotalUniqueRequestCount);
        Assert.Equal(2, result.CalculatedRequestCount);
        Assert.Equal(1, result.UnknownRequestCount);
        Assert.Equal(0.005m, Assert.Single(result.CurrencyTotals).CalculatedSubtotal);
        Assert.False(result.CompleteFinancialExposureKnown);
    }

    [Fact]
    public void COST_R1_InconsistentMonetaryCategoriesAreExcludedFromTotals()
    {
        var inconsistent = CreateCost(UsageCostStatus.Calculated, 0.002m) with { InputCost = 0.001m };

        var result = _aggregator.Aggregate(new UsageCostAggregationQuery(), [inconsistent]);

        Assert.Equal(1, result.InvalidRequestCount);
        Assert.Null(Assert.Single(result.Records).TotalCost);
        Assert.False(result.CompleteFinancialExposureKnown);
    }

    [Fact]
    public void InvalidRetentionEvidenceCannotContributeToCalculatedAggregateSubtotal()
    {
        var valid = CreateCost(UsageCostStatus.Calculated, 0.002m);
        var invalid = valid with
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
            {
                [nameof(CacheWriteRetention.ThirtyMinutes)] = new(
                    -1, BillingEvidenceStatus.Available, BillingEvidenceSource.VerifiedRawProviderResponse)
            }
        };

        var result = _aggregator.Aggregate(new UsageCostAggregationQuery(), [invalid]);

        Assert.Equal(1, result.InvalidRequestCount);
        Assert.Equal(0, result.CalculatedRequestCount);
        Assert.Null(Assert.Single(result.CurrencyTotals).CalculatedSubtotal);
        Assert.Null(Assert.Single(result.Records).TotalCost);
        Assert.False(result.CompleteFinancialExposureKnown);
    }

    [Fact]
    public void COST_R1_CoverageRejectsFinancialIdentityMismatch()
    {
        var usageCost = CreateCost(UsageCostStatus.Calculated, 0.002m);
        var usage = CreateUsage(usageCost);
        var mismatched = usageCost with { EmployeeIdentity = "OtherEmployee" };

        var result = _aggregator.Aggregate(new UsageCostAggregationQuery(), [usage], [mismatched]);

        Assert.Equal(1, result.InvalidRequestCount);
        Assert.False(result.CompleteFinancialExposureKnown);
        Assert.Null(Assert.Single(result.Records).TotalCost);
    }

    [Fact]
    public void COST_R1_RecordedConflictPreventsCompleteCoverage()
    {
        var recorder = new InMemoryUsageRecorder();
        var cost = CreateCost(UsageCostStatus.Calculated, 0.002m);
        Assert.Equal(FinancialRecordDisposition.Added, recorder.RecordFinancial(cost));
        Assert.Equal(FinancialRecordDisposition.ConflictingDuplicate,
            recorder.RecordFinancial(cost with { Reason = "conflicting result" }));
        var snapshot = recorder.GetFinancialSnapshot();

        var result = _aggregator.Aggregate(
            new UsageCostAggregationQuery(), [CreateUsage(cost)], snapshot.Records, snapshot.ConflictingRequestIds);

        Assert.Equal(1, result.InvalidRequestCount);
        Assert.False(result.CompleteFinancialExposureKnown);
        Assert.Null(Assert.Single(result.Records).TotalCost);
    }

    private static UsageCostRecord CreateCost(
        UsageCostStatus status,
        decimal? amount,
        string? currency = "USD")
    {
        var hasAmount = status is UsageCostStatus.Calculated or UsageCostStatus.KnownZero or UsageCostStatus.Estimated;
        return new UsageCostRecord(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "CTO",
            "OpenAI",
            "reported-model",
            Guid.NewGuid(),
            currency,
            hasAmount ? amount : null,
            hasAmount ? 0m : null,
            hasAmount ? 0m : null,
            hasAmount ? amount : null,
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
            Start,
            hasAmount ? 0m : null,
            status is UsageCostStatus.Calculated or UsageCostStatus.KnownZero ? CreateEvidence() : null);
    }

    private static BillingMetadataEvidence CreateEvidence() =>
        new(
            new(1000, BillingEvidenceStatus.Available, BillingEvidenceSource.MicrosoftExtensionsAi),
            new(500, BillingEvidenceStatus.Available, BillingEvidenceSource.MicrosoftExtensionsAi),
            new(1500, BillingEvidenceStatus.Available, BillingEvidenceSource.MicrosoftExtensionsAi),
            new(200, BillingEvidenceStatus.Available, BillingEvidenceSource.MicrosoftExtensionsAi),
            new(0, BillingEvidenceStatus.Available, BillingEvidenceSource.VerifiedRawProviderResponse),
            null,
            BillingEvidenceStatus.Available,
            BillingEvidenceStatus.Unavailable,
            null,
            null,
            true,
            BillingEvidenceSource.MicrosoftExtensionsAi);

    private static Organization.Contracts.Usage.TokenUsageRecord CreateUsage(UsageCostRecord cost) =>
        new(
            cost.RequestId,
            cost.ExecutionId,
            cost.AssignmentId,
            cost.AgentName,
            cost.Provider,
            cost.RequestedModel!,
            cost.Model,
            1000,
            500,
            1500,
            200,
            cost.RequestOccurredAt,
            cost.RequestOccurredAt.AddSeconds(1),
            TimeSpan.FromSeconds(1),
            Organization.Contracts.Usage.UsageExecutionStatus.Completed,
            null,
            false,
            cost.RequestedProcessingTier,
            cost.ActualProcessingTier,
            cost.ProviderRequestId,
            cost.ProviderCompletionId,
            null,
            0,
            cost.BillingEvidence,
            cost.EmployeeIdentity,
            cost.PricingRegion,
            cost.Currency,
            cost.OrganizationIdentity)
        {
            CacheWriteRetentionTokens = cost.CacheWriteRetentionTokens
        };
}
