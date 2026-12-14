using Organization.Application.Interfaces.Financial;
using Organization.Application.Services.Financial;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;
using Organization.Infrastructure.Financial;

namespace AgentEvaluationTests.Financial;

public sealed class FinancialCalculationProvenanceTests
{
    private static readonly DateTimeOffset CalculationTime =
        new(2026, 2, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void R3_001_AuthenticCalculatorResultIsIncludedInVerifiedSubtotal()
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var aggregator = new UsageCostAggregator(calculator);
        var usage = FinancialCostTestData.CreateUsage();
        var cost = calculator.Calculate(usage, CalculationTime);

        var result = Aggregate(aggregator, usage, cost);

        Assert.Equal(UsageCostStatus.Calculated, Assert.Single(result.Records).Status);
        Assert.Equal(cost.TotalCost, Assert.Single(result.CurrencyTotals).CalculatedSubtotal);
        Assert.True(result.CompleteFinancialExposureKnown);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void R3_002_And_R3_003_ConsistentlyChangedAmountIsRejected(int deltaUnits)
    {
        const decimal deltaPerUnit = 0.000001m;
        var delta = deltaUnits * deltaPerUnit;
        var calculator = FinancialCostTestData.CreateCalculator();
        var aggregator = new UsageCostAggregator(calculator);
        var usage = FinancialCostTestData.CreateUsage();
        var authentic = calculator.Calculate(usage, CalculationTime);
        var altered = authentic with
        {
            InputCost = authentic.InputCost + delta,
            TotalCost = authentic.TotalCost + delta
        };

        var result = Aggregate(aggregator, usage, altered);

        AssertUnverified(result, UsageCostStatus.InvalidUsage);
    }

    [Fact]
    public void R3_004_ChangedCategoriesWithUnchangedTotalAreRejected()
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var aggregator = new UsageCostAggregator(calculator);
        var usage = FinancialCostTestData.CreateUsage();
        var authentic = calculator.Calculate(usage, CalculationTime);
        var altered = authentic with
        {
            InputCost = authentic.InputCost + 0.000001m,
            OutputCost = authentic.OutputCost - 0.000001m
        };

        AssertUnverified(Aggregate(aggregator, usage, altered), UsageCostStatus.InvalidUsage);
    }

    [Fact]
    public void R3_005_FabricatedPricingSnapshotIdentityIsRejected()
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var usage = FinancialCostTestData.CreateUsage();
        var authentic = calculator.Calculate(usage, CalculationTime);
        var altered = authentic with { PricingId = Guid.NewGuid() };

        AssertUnverified(Aggregate(new UsageCostAggregator(calculator), usage, altered), UsageCostStatus.InvalidUsage);
    }

    [Fact]
    public void R3_006_IncorrectContextBandPricingIsRejected()
    {
        var shortBand = FinancialCostTestData.CreateSnapshot(
            maximumInputTokens: 499,
            maximumSupportedInputTokens: 999,
            inputRate: 0.10m,
            cachedInputRate: 0.01m);
        var longBand = FinancialCostTestData.CreateSnapshot(
            minimumInputTokens: 500,
            maximumInputTokens: 999,
            maximumSupportedInputTokens: 999,
            inputRate: 0.20m,
            cachedInputRate: 0.01m);
        var calculator = FinancialCostTestData.CreateCalculator(shortBand, longBand);
        var usage = FinancialCostTestData.CreateUsage(input: 200, output: 0, cached: 0);
        var authentic = calculator.Calculate(usage, CalculationTime);
        var altered = authentic with
        {
            PricingId = longBand.PricingId,
            InputCost = 0.00004m,
            TotalCost = 0.00004m
        };

        AssertUnverified(Aggregate(new UsageCostAggregator(calculator), usage, altered), UsageCostStatus.InvalidUsage);
    }

    [Fact]
    public void R3_007_IncorrectCacheWritePricingIsRejected()
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var usage = FinancialCostTestData.CreateUsage(input: 1000, output: 0, cached: 0, cacheWrite: 100);
        var authentic = calculator.Calculate(usage, CalculationTime);
        var alteredCacheWriteCost = authentic.CacheWriteCost + 0.00001m;
        var altered = authentic with
        {
            CacheWriteCost = alteredCacheWriteCost,
            TotalCost = authentic.InputCost + authentic.CachedInputCost + alteredCacheWriteCost + authentic.OutputCost
        };

        AssertUnverified(Aggregate(new UsageCostAggregator(calculator), usage, altered), UsageCostStatus.InvalidUsage);
    }

    [Fact]
    public void R3_008_FabricatedKnownZeroIsRejected()
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var usage = FinancialCostTestData.CreateUsage();
        var authentic = calculator.Calculate(usage, CalculationTime);
        var fabricated = authentic with
        {
            InputCost = 0m,
            CachedInputCost = 0m,
            CacheWriteCost = 0m,
            OutputCost = 0m,
            TotalCost = 0m,
            Status = UsageCostStatus.KnownZero,
            Reason = "Fabricated zero"
        };

        AssertUnverified(Aggregate(new UsageCostAggregator(calculator), usage, fabricated), UsageCostStatus.InvalidUsage);
    }

    [Fact]
    public void R3_009_GenuineKnownZeroIsAccepted()
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var usage = FinancialCostTestData.CreateUsage(input: 0, output: 0, cached: 0);
        var cost = calculator.Calculate(usage, CalculationTime);

        var result = Aggregate(new UsageCostAggregator(calculator), usage, cost);

        Assert.Equal(1, result.KnownZeroRequestCount);
        Assert.Equal(0m, Assert.Single(result.CurrencyTotals).CalculatedSubtotal);
        Assert.True(result.CompleteFinancialExposureKnown);
    }

    [Fact]
    public void R3_010_ModifiedBillingProfileIsRejected()
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var usage = FinancialCostTestData.CreateUsage();
        var altered = calculator.Calculate(usage, CalculationTime) with { BillingProfile = "OtherProfile" };

        AssertUnverified(Aggregate(new UsageCostAggregator(calculator), usage, altered), UsageCostStatus.InvalidUsage);
    }

    [Fact]
    public void R3_011_UnsupportedReconciliationClaimIsRejected()
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var usage = FinancialCostTestData.CreateUsage();
        var altered = calculator.Calculate(usage, CalculationTime) with
        {
            ReconciliationStatus = UsageCostReconciliationStatus.Pending
        };

        AssertUnverified(Aggregate(new UsageCostAggregator(calculator), usage, altered), UsageCostStatus.InvalidUsage);
    }

    [Fact]
    public void R3_012_DefaultCalculationTimestampIsRejected()
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var usage = FinancialCostTestData.CreateUsage();
        var altered = calculator.Calculate(usage, CalculationTime) with { CalculatedAt = default };

        AssertUnverified(Aggregate(new UsageCostAggregator(calculator), usage, altered), UsageCostStatus.InvalidUsage);
    }

    [Fact]
    public void R3_013_DifferentValidCalculationTimesRemainEquivalent()
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var usage = FinancialCostTestData.CreateUsage();
        var cost = calculator.Calculate(usage, CalculationTime) with { CalculatedAt = CalculationTime.AddHours(1) };

        var result = Aggregate(new UsageCostAggregator(calculator), usage, cost);

        Assert.Equal(1, result.CalculatedRequestCount);
        Assert.Equal(cost.TotalCost, Assert.Single(result.CurrencyTotals).CalculatedSubtotal);
    }

    [Fact]
    public void R3_014_HistoricalSnapshotReproducesOriginalCalculation()
    {
        var oldPricing = FinancialCostTestData.CreateSnapshot(
            effectiveFrom: FinancialCostTestData.EffectiveDate,
            effectiveUntil: FinancialCostTestData.EffectiveDate.AddDays(10),
            inputRate: 2.50m);
        var newPricing = FinancialCostTestData.CreateSnapshot(
            effectiveFrom: FinancialCostTestData.EffectiveDate.AddDays(10),
            inputRate: 9m);
        var calculator = FinancialCostTestData.CreateCalculator(oldPricing, newPricing);
        var usage = FinancialCostTestData.CreateUsage(startedAt: FinancialCostTestData.EffectiveDate.AddDays(5));
        var cost = calculator.Calculate(usage, CalculationTime);

        var result = Aggregate(new UsageCostAggregator(calculator), usage, cost);

        Assert.Equal(oldPricing.PricingId, Assert.Single(result.Records).PricingId);
        Assert.Equal(cost.TotalCost, Assert.Single(result.CurrencyTotals).CalculatedSubtotal);
    }

    [Fact]
    public void R3_015_NewPricingDoesNotReplaceOriginallyApplicableSnapshot()
    {
        var originalPricing = FinancialCostTestData.CreateSnapshot(
            effectiveFrom: FinancialCostTestData.EffectiveDate,
            effectiveUntil: FinancialCostTestData.EffectiveDate.AddDays(10),
            inputRate: 2.50m);
        var laterPricing = FinancialCostTestData.CreateSnapshot(
            effectiveFrom: FinancialCostTestData.EffectiveDate.AddDays(10),
            inputRate: 9m);
        var calculator = FinancialCostTestData.CreateCalculator(originalPricing, laterPricing);
        var usage = FinancialCostTestData.CreateUsage(startedAt: FinancialCostTestData.EffectiveDate.AddDays(5));
        var expected = calculator.Calculate(usage, CalculationTime);

        var aggregate = Aggregate(new UsageCostAggregator(calculator), usage, expected);

        Assert.Equal(originalPricing.PricingId, Assert.Single(aggregate.Records).PricingId);
        Assert.Equal(expected.TotalCost, Assert.Single(aggregate.CurrencyTotals).CalculatedSubtotal);
    }

    [Fact]
    public void R3_016_MissingHistoricalPricingCannotProduceVerifiedSubtotal()
    {
        var historicalCalculator = FinancialCostTestData.CreateCalculator(
            FinancialCostTestData.CreateSnapshot(effectiveFrom: FinancialCostTestData.EffectiveDate));
        var usage = FinancialCostTestData.CreateUsage(startedAt: FinancialCostTestData.EffectiveDate.AddDays(-1));
        var fabricatedCandidate = historicalCalculator.Calculate(usage, CalculationTime);
        var verifier = FinancialCostTestData.CreateCalculator(
            FinancialCostTestData.CreateSnapshot(effectiveFrom: FinancialCostTestData.EffectiveDate.AddDays(1)));

        AssertUnverified(Aggregate(new UsageCostAggregator(verifier), usage, fabricatedCandidate), UsageCostStatus.MissingPricing);
    }

    [Fact]
    public void R3_017_UnauthorizedHistoricalPricingCannotProduceVerifiedSubtotal()
    {
        var approved = FinancialCostTestData.CreateSnapshot();
        var unauthorized = FinancialCostTestData.CreateSnapshot(authorization: PricingAuthorization.EstimationOnly);
        var usage = FinancialCostTestData.CreateUsage();
        var candidate = FinancialCostTestData.CreateCalculator(approved).Calculate(usage, CalculationTime);

        AssertUnverified(
            Aggregate(new UsageCostAggregator(FinancialCostTestData.CreateCalculator(unauthorized)), usage, candidate),
            UsageCostStatus.UnauthorizedPricing);
    }

    [Fact]
    public void R3_018_AmbiguousHistoricalPricingCannotProduceVerifiedSubtotal()
    {
        var approved = FinancialCostTestData.CreateCalculator();
        var usage = FinancialCostTestData.CreateUsage();
        var candidate = approved.Calculate(usage, CalculationTime);
        var ambiguousCalculator = new ActualUsageCostCalculator(
            new ResolutionCatalog(PricingResolutionStatus.Ambiguous));

        AssertUnverified(Aggregate(new UsageCostAggregator(ambiguousCalculator), usage, candidate), UsageCostStatus.AmbiguousPricing);
    }

    [Fact]
    public void R3_019_LegacyAggregationCannotAcceptUnverifiedActualAmounts()
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var usage = FinancialCostTestData.CreateUsage();
        var cost = calculator.Calculate(usage, CalculationTime);

        var result = new UsageCostAggregator(calculator).Aggregate(usage.ExecutionId!.Value, [cost]);

        Assert.Equal(0, result.CalculatedRequestCount);
        Assert.Equal(1, result.UnknownCostRequestCount);
        Assert.Null(result.CalculatedSubtotal);
        Assert.Null(result.ReportedCostSubtotal);
        Assert.Null(Assert.Single(result.Costs).TotalCost);
    }

    [Fact]
    public void R3_020_FinancialOnlyAggregationCannotAcceptUnverifiedActualAmounts()
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var usage = FinancialCostTestData.CreateUsage();
        var cost = calculator.Calculate(usage, CalculationTime);

        var result = new UsageCostAggregator(calculator).Aggregate(new UsageCostAggregationQuery(), [cost]);

        Assert.Equal(0, result.CalculatedRequestCount);
        Assert.Equal(1, result.UnknownRequestCount);
        Assert.Null(Assert.Single(result.CurrencyTotals).CalculatedSubtotal);
        Assert.False(result.CompleteFinancialExposureKnown);
    }

    [Fact]
    public void R3_021_FinancialOnlyAggregationCannotAcceptUnverifiedKnownZeroAmounts()
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var usage = FinancialCostTestData.CreateUsage(input: 0, output: 0, cached: 0);
        var cost = calculator.Calculate(usage, CalculationTime);

        var result = new UsageCostAggregator(calculator).Aggregate(new UsageCostAggregationQuery(), [cost]);

        Assert.Equal(0, result.KnownZeroRequestCount);
        Assert.Equal(1, result.UnknownRequestCount);
        Assert.Null(Assert.Single(result.CurrencyTotals).CalculatedSubtotal);
        Assert.False(result.CompleteFinancialExposureKnown);
    }

    [Fact]
    public void R3_022_EstimatesRemainSeparateFromActualSubtotals()
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var usage = FinancialCostTestData.CreateUsage();
        var actual = calculator.Calculate(usage, CalculationTime);
        var estimate = actual with
        {
            Status = UsageCostStatus.Estimated,
            Reason = "Synthetic estimate"
        };

        var result = new UsageCostAggregator(calculator).Aggregate(new UsageCostAggregationQuery(), [estimate]);

        var currency = Assert.Single(result.CurrencyTotals);
        Assert.Null(currency.CalculatedSubtotal);
        Assert.Equal(estimate.TotalCost, currency.EstimatedSubtotal);
        Assert.Equal(1, result.EstimatedRequestCount);
        Assert.False(result.CompleteFinancialExposureKnown);
    }

    [Fact]
    public void R3_023_MissingFinancialResultRemainsUnresolved()
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var usage = FinancialCostTestData.CreateUsage();

        var result = new UsageCostAggregator(calculator).Aggregate(
            new UsageCostAggregationQuery(), [usage], Array.Empty<UsageCostRecord>());

        Assert.Equal(1, result.UnknownRequestCount);
        Assert.Null(Assert.Single(result.Records).TotalCost);
        Assert.Null(Assert.Single(result.CurrencyTotals).CalculatedSubtotal);
        Assert.False(result.CompleteFinancialExposureKnown);
    }

    [Fact]
    public void R3_024_IdenticalDuplicateSubmissionsContributeOnceAndRecalculateOnce()
    {
        var realCalculator = FinancialCostTestData.CreateCalculator();
        var countingCalculator = new CountingCalculator(realCalculator);
        var aggregator = new UsageCostAggregator(countingCalculator);
        var usage = FinancialCostTestData.CreateUsage();
        var cost = realCalculator.Calculate(usage, CalculationTime);

        var result = aggregator.Aggregate(new UsageCostAggregationQuery(), [usage], [cost, cost]);

        Assert.Equal(1, result.CalculatedRequestCount);
        Assert.Equal(cost.TotalCost, Assert.Single(result.CurrencyTotals).CalculatedSubtotal);
        Assert.Equal(1, countingCalculator.CallCount);
    }

    [Fact]
    public void R3_025_ConflictingDuplicateSubmissionsRemainObservable()
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var usage = FinancialCostTestData.CreateUsage();
        var cost = calculator.Calculate(usage, CalculationTime);
        var conflicting = cost with
        {
            InputCost = cost.InputCost + 0.000001m,
            TotalCost = cost.TotalCost + 0.000001m
        };

        var result = new UsageCostAggregator(calculator).Aggregate(
            new UsageCostAggregationQuery(), [usage], [cost, conflicting]);

        Assert.Equal(1, result.InvalidRequestCount);
        Assert.Null(Assert.Single(result.Records).TotalCost);
        Assert.False(result.CompleteFinancialExposureKnown);
    }

    [Fact]
    public void R3_026_NormalizationCannotConcealConflictingOriginalSubmissions()
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var usage = FinancialCostTestData.CreateUsage();
        var cost = calculator.Calculate(usage, CalculationTime);
        var conflicting = cost with
        {
            InputCost = cost.InputCost + 0.000001m,
            TotalCost = cost.TotalCost + 0.000001m
        };

        var result = new UsageCostAggregator(calculator).Aggregate(
            new UsageCostAggregationQuery(), [cost, conflicting]);

        Assert.Equal(1, result.InvalidRequestCount);
        Assert.Null(Assert.Single(result.Records).TotalCost);
        Assert.False(result.CompleteFinancialExposureKnown);
    }

    [Fact]
    public void R3_027_AttributionFilterCannotConcealSelectedRequestsConflictingSubmission()
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var usage = FinancialCostTestData.CreateUsage();
        var cost = calculator.Calculate(usage, CalculationTime) with { EmployeeIdentity = "CTO" };
        var conflicting = cost with
        {
            EmployeeIdentity = "SRE",
            InputCost = cost.InputCost + 0.000001m,
            TotalCost = cost.TotalCost + 0.000001m
        };

        var result = new UsageCostAggregator(calculator).Aggregate(
            new UsageCostAggregationQuery(employeeIdentity: "CTO"), [cost, conflicting]);

        Assert.Equal(1, result.InvalidRequestCount);
        Assert.Equal("CTO", Assert.Single(result.Records).EmployeeIdentity);
        Assert.Null(Assert.Single(result.Records).TotalCost);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void R3_SRC_005_ConflictingCalculatedCandidatesAreInvalidInEitherOrder(bool matchingCandidateFirst)
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var usage = FinancialCostTestData.CreateUsage();
        var matching = calculator.Calculate(usage, CalculationTime) with { EmployeeIdentity = "CTO" };
        var conflicting = matching with
        {
            EmployeeIdentity = "SRE",
            InputCost = matching.InputCost + 0.000001m,
            TotalCost = matching.TotalCost + 0.000001m
        };
        var candidates = matchingCandidateFirst
            ? new[] { matching, conflicting }
            : new[] { conflicting, matching };

        var result = new UsageCostAggregator(calculator).Aggregate(
            new UsageCostAggregationQuery(employeeIdentity: "CTO"), candidates);

        var record = Assert.Single(result.Records);
        Assert.Equal(1, result.TotalUniqueRequestCount);
        Assert.Equal(1, result.InvalidRequestCount);
        Assert.Equal(0, result.CalculatedRequestCount);
        Assert.Equal("CTO", record.EmployeeIdentity);
        Assert.Equal(UsageCostStatus.InvalidUsage, record.Status);
        Assert.Null(record.InputCost);
        Assert.Null(record.CachedInputCost);
        Assert.Null(record.CacheWriteCost);
        Assert.Null(record.OutputCost);
        Assert.Null(record.TotalCost);
        Assert.Null(Assert.Single(result.CurrencyTotals).CalculatedSubtotal);
        Assert.False(result.CompleteFinancialExposureKnown);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void R3_SRC_005_ConflictingEstimatedCandidatesAreInvalidInEitherOrder(bool matchingCandidateFirst)
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var usage = FinancialCostTestData.CreateUsage();
        var matching = calculator.Calculate(usage, CalculationTime) with
        {
            EmployeeIdentity = "CTO",
            Status = UsageCostStatus.Estimated,
            Reason = "Synthetic estimate"
        };
        var conflicting = matching with
        {
            EmployeeIdentity = "SRE",
            InputCost = matching.InputCost + 0.000001m,
            TotalCost = matching.TotalCost + 0.000001m
        };
        var candidates = matchingCandidateFirst
            ? new[] { matching, conflicting }
            : new[] { conflicting, matching };

        var result = new UsageCostAggregator(calculator).Aggregate(
            new UsageCostAggregationQuery(employeeIdentity: "CTO"), candidates);

        var record = Assert.Single(result.Records);
        var currency = Assert.Single(result.CurrencyTotals);
        Assert.Equal(1, result.TotalUniqueRequestCount);
        Assert.Equal(1, result.InvalidRequestCount);
        Assert.Equal(0, result.EstimatedRequestCount);
        Assert.Equal("CTO", record.EmployeeIdentity);
        Assert.Equal(UsageCostStatus.InvalidUsage, record.Status);
        Assert.Null(record.InputCost);
        Assert.Null(record.CachedInputCost);
        Assert.Null(record.CacheWriteCost);
        Assert.Null(record.OutputCost);
        Assert.Null(record.TotalCost);
        Assert.Null(currency.EstimatedSubtotal);
        Assert.Null(currency.CalculatedSubtotal);
        Assert.False(result.CompleteFinancialExposureKnown);
    }

    [Theory]
    [InlineData("employee", true)]
    [InlineData("employee", false)]
    [InlineData("execution", true)]
    [InlineData("execution", false)]
    [InlineData("assignment", true)]
    [InlineData("assignment", false)]
    [InlineData("time", true)]
    [InlineData("time", false)]
    public void R3_SRC_006_AttributionFiltersCannotConcealDuplicateUsage(string dimension, bool matchingFirst)
    {
        var realCalculator = FinancialCostTestData.CreateCalculator();
        var countingCalculator = new CountingCalculator(realCalculator);
        var matching = FinancialCostTestData.CreateUsage();
        var other = dimension switch
        {
            "employee" => matching with { EmployeeIdentity = "SRE" },
            "execution" => matching with { ExecutionId = Guid.NewGuid() },
            "assignment" => matching with { AssignmentId = Guid.NewGuid() },
            "time" => matching with { StartedAt = matching.StartedAt.AddDays(-1) },
            _ => throw new ArgumentOutOfRangeException(nameof(dimension))
        };
        var query = dimension switch
        {
            "employee" => new UsageCostAggregationQuery(employeeIdentity: matching.EmployeeIdentity),
            "execution" => new UsageCostAggregationQuery(executionId: matching.ExecutionId),
            "assignment" => new UsageCostAggregationQuery(assignmentId: matching.AssignmentId),
            "time" => new UsageCostAggregationQuery(startInclusive: matching.StartedAt, endExclusive: matching.StartedAt.AddHours(1)),
            _ => throw new ArgumentOutOfRangeException(nameof(dimension))
        };
        var cost = realCalculator.Calculate(matching, CalculationTime);
        Assert.Equal(UsageCostStatus.Calculated, cost.Status);
        var originalMatching = matching with { };
        var originalOther = other with { };
        var originalCost = cost with { };
        var originalRetention = cost.CacheWriteRetentionTokens.ToArray();
        var usages = matchingFirst ? new[] { matching, other } : new[] { other, matching };

        var result = new UsageCostAggregator(countingCalculator).Aggregate(query, usages, [cost]);

        Assert.Equal(1, result.TotalUniqueRequestCount);
        Assert.Equal(1, result.InvalidRequestCount);
        Assert.Equal(0, result.EstimatedRequestCount);
        AssertUnverified(result, UsageCostStatus.InvalidUsage);
        var selected = Assert.Single(result.Records);
        Assert.Equal(matching.EmployeeIdentity, selected.EmployeeIdentity);
        Assert.Equal(matching.ExecutionId, selected.ExecutionId);
        Assert.Equal(matching.AssignmentId, selected.AssignmentId);
        Assert.Equal(matching.StartedAt, selected.RequestOccurredAt);
        Assert.Null(Assert.Single(result.CurrencyTotals).EstimatedSubtotal);
        Assert.Equal(0, countingCalculator.CallCount);
        Assert.Equal(originalMatching, matching);
        Assert.Equal(originalOther, other);
        Assert.True(originalCost.IsFinanciallyEquivalentTo(cost));
        Assert.Equal(originalRetention, cost.CacheWriteRetentionTokens.ToArray());
    }

    [Theory]
    [InlineData(UsageCostStatus.Calculated, true)]
    [InlineData(UsageCostStatus.Calculated, false)]
    [InlineData(UsageCostStatus.KnownZero, true)]
    [InlineData(UsageCostStatus.KnownZero, false)]
    [InlineData(UsageCostStatus.Estimated, true)]
    [InlineData(UsageCostStatus.Estimated, false)]
    public void R3_SRC_006_DuplicateUsageCannotContributeAnyMonetaryStatus(UsageCostStatus status, bool matchingFirst)
    {
        var realCalculator = FinancialCostTestData.CreateCalculator();
        var countingCalculator = new CountingCalculator(realCalculator);
        var matching = status == UsageCostStatus.KnownZero
            ? FinancialCostTestData.CreateUsage(input: 0, output: 0, cached: 0)
            : FinancialCostTestData.CreateUsage();
        var cost = realCalculator.Calculate(matching, CalculationTime);
        Assert.Equal(status == UsageCostStatus.KnownZero ? UsageCostStatus.KnownZero : UsageCostStatus.Calculated, cost.Status);
        if (status == UsageCostStatus.Estimated)
        {
            cost = cost with { Status = status, Reason = "Synthetic estimate" };
        }
        var other = matching with { EmployeeIdentity = "SRE" };
        var usages = matchingFirst ? new[] { matching, other } : new[] { other, matching };

        var result = new UsageCostAggregator(countingCalculator).Aggregate(
            new UsageCostAggregationQuery(employeeIdentity: matching.EmployeeIdentity), usages, [cost]);

        Assert.Equal(1, result.TotalUniqueRequestCount);
        Assert.Equal(1, result.InvalidRequestCount);
        Assert.Equal(0, result.EstimatedRequestCount);
        AssertUnverified(result, UsageCostStatus.InvalidUsage);
        Assert.Equal(matching.EmployeeIdentity, Assert.Single(result.Records).EmployeeIdentity);
        Assert.Null(Assert.Single(result.CurrencyTotals).EstimatedSubtotal);
        Assert.Equal(0, countingCalculator.CallCount);
    }

    [Fact]
    public void R3_SRC_006_IdenticalDuplicateUsageIsInvalidWithoutRecalculation()
    {
        var realCalculator = FinancialCostTestData.CreateCalculator();
        var countingCalculator = new CountingCalculator(realCalculator);
        var usage = FinancialCostTestData.CreateUsage();
        var cost = realCalculator.Calculate(usage, CalculationTime);

        var result = new UsageCostAggregator(countingCalculator).Aggregate(
            new UsageCostAggregationQuery(employeeIdentity: usage.EmployeeIdentity), [usage, usage], [cost]);

        Assert.Equal(1, result.TotalUniqueRequestCount);
        Assert.Equal(1, result.InvalidRequestCount);
        Assert.Equal(0, result.EstimatedRequestCount);
        AssertUnverified(result, UsageCostStatus.InvalidUsage);
        Assert.Null(Assert.Single(result.CurrencyTotals).EstimatedSubtotal);
        Assert.Equal(0, countingCalculator.CallCount);
    }

    [Fact]
    public void R3_SRC_006_UnrelatedDuplicateGroupsAreExcludedAndUniqueUsageIsVerified()
    {
        var realCalculator = FinancialCostTestData.CreateCalculator();
        var countingCalculator = new CountingCalculator(realCalculator);
        var selected = FinancialCostTestData.CreateUsage();
        var unrelated = FinancialCostTestData.CreateUsage() with { EmployeeIdentity = "SRE" };
        var selectedCost = realCalculator.Calculate(selected, CalculationTime);
        var unrelatedCost = realCalculator.Calculate(unrelated, CalculationTime);

        var result = new UsageCostAggregator(countingCalculator).Aggregate(
            new UsageCostAggregationQuery(employeeIdentity: selected.EmployeeIdentity),
            [unrelated, selected, unrelated], [unrelatedCost, selectedCost]);

        Assert.Equal(1, result.TotalUniqueRequestCount);
        Assert.Equal(1, result.CalculatedRequestCount);
        Assert.Equal(0, result.InvalidRequestCount);
        Assert.Equal(selected.RequestId, Assert.Single(result.Records).RequestId);
        Assert.Equal(selectedCost.TotalCost, Assert.Single(result.CurrencyTotals).CalculatedSubtotal);
        Assert.True(result.CompleteFinancialExposureKnown);
        Assert.Equal(1, countingCalculator.CallCount);
    }

    [Fact]
    public void R3_028_MixedValidAndInvalidResultsIncludeOnlyVerifiedAmounts()
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var firstUsage = FinancialCostTestData.CreateUsage();
        var secondUsage = FinancialCostTestData.CreateUsage();
        var valid = calculator.Calculate(firstUsage, CalculationTime);
        var forged = calculator.Calculate(secondUsage, CalculationTime) with
        {
            InputCost = 0.000001m,
            TotalCost = 0.000001m
        };

        var result = new UsageCostAggregator(calculator).Aggregate(
            new UsageCostAggregationQuery(), [firstUsage, secondUsage], [valid, forged]);

        Assert.Equal(1, result.CalculatedRequestCount);
        Assert.Equal(1, result.InvalidRequestCount);
        Assert.Equal(valid.TotalCost, Assert.Single(result.CurrencyTotals).CalculatedSubtotal);
        Assert.False(result.CompleteFinancialExposureKnown);
    }

    [Fact]
    public void R3_029_AggregationDoesNotModifyOriginalUsageOrFinancialEvidence()
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var usage = FinancialCostTestData.CreateUsage(cacheWrite: 100);
        var cost = calculator.Calculate(usage, CalculationTime);
        var originalUsage = usage;
        var originalTotal = cost.TotalCost;
        var originalRetention = cost.CacheWriteRetentionTokens.ToArray();

        _ = new UsageCostAggregator(calculator).Aggregate(
            new UsageCostAggregationQuery(), [usage], [cost]);

        Assert.Same(originalUsage, usage);
        Assert.Equal(originalTotal, cost.TotalCost);
        Assert.Equal(originalRetention, cost.CacheWriteRetentionTokens.ToArray());
        Assert.True(cost.IsFinanciallyEquivalentTo(calculator.Calculate(usage, cost.CalculatedAt)));
    }

    [Fact]
    public void MissingStreamingTerminalEvidenceCannotBePresentedAsVerifiedActualCost()
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var usage = FinancialCostTestData.CreateUsage(isStreaming: true);
        var nonStreamingCalculation = calculator.Calculate(usage with { IsStreaming = false }, CalculationTime);

        var result = Aggregate(new UsageCostAggregator(calculator), usage, nonStreamingCalculation);

        AssertUnverified(result, UsageCostStatus.Unknown);
    }

    [Fact]
    public void OperationalVerificationFailureIsSurfacedAndCannotAcceptRecordedAmount()
    {
        var usage = FinancialCostTestData.CreateUsage();
        var realCalculator = FinancialCostTestData.CreateCalculator();
        var cost = realCalculator.Calculate(usage, CalculationTime);
        var failingCalculator = new CountingCalculator(realCalculator)
        {
            Failure = new InvalidOperationException("Verification service failed.")
        };

        var exception = Assert.Throws<InvalidOperationException>(() =>
            new UsageCostAggregator(failingCalculator).Aggregate(
                new UsageCostAggregationQuery(), [usage], [cost]));

        Assert.Equal("Verification service failed.", exception.Message);
        Assert.Equal(1, failingCalculator.CallCount);
    }

    [Fact]
    public void CancellationDuringVerificationRemainsObservable()
    {
        var cancellation = new OperationCanceledException("Verification cancelled.");
        var realCalculator = FinancialCostTestData.CreateCalculator();
        var usage = FinancialCostTestData.CreateUsage();
        var cost = realCalculator.Calculate(usage, CalculationTime);
        var cancellingCalculator = new CountingCalculator(realCalculator)
        {
            Failure = cancellation
        };

        var thrown = Assert.Throws<OperationCanceledException>(() =>
            new UsageCostAggregator(cancellingCalculator).Aggregate(
                new UsageCostAggregationQuery(), [usage], [cost]));

        Assert.Same(cancellation, thrown);
    }

    [Fact]
    public void RepeatedAggregationProducesDeterministicResults()
    {
        var calculator = FinancialCostTestData.CreateCalculator();
        var usage = FinancialCostTestData.CreateUsage();
        var cost = calculator.Calculate(usage, CalculationTime);
        var aggregator = new UsageCostAggregator(calculator);

        var first = Aggregate(aggregator, usage, cost);
        var second = Aggregate(aggregator, usage, cost);

        Assert.Equal(first.TotalUniqueRequestCount, second.TotalUniqueRequestCount);
        Assert.Equal(first.CalculatedRequestCount, second.CalculatedRequestCount);
        Assert.Equal(first.CompleteFinancialExposureKnown, second.CompleteFinancialExposureKnown);
        Assert.True(first.Records.Single().IsFinanciallyEquivalentTo(second.Records.Single()));
        Assert.Equal(first.CurrencyTotals.Single(), second.CurrencyTotals.Single());
    }

    private static UsageCostAggregate Aggregate(
        IUsageCostAggregator aggregator,
        TokenUsageRecord usage,
        UsageCostRecord cost) =>
        aggregator.Aggregate(new UsageCostAggregationQuery(), [usage], [cost]);

    private static void AssertUnverified(UsageCostAggregate result, UsageCostStatus expectedStatus)
    {
        var record = Assert.Single(result.Records);
        Assert.Equal(expectedStatus, record.Status);
        Assert.Null(record.InputCost);
        Assert.Null(record.CachedInputCost);
        Assert.Null(record.CacheWriteCost);
        Assert.Null(record.OutputCost);
        Assert.Null(record.TotalCost);
        Assert.Equal(0, result.CalculatedRequestCount);
        Assert.Equal(0, result.KnownZeroRequestCount);
        Assert.Null(Assert.Single(result.CurrencyTotals).CalculatedSubtotal);
        Assert.False(result.CompleteFinancialExposureKnown);
    }

    private sealed class CountingCalculator(IActualUsageCostCalculator inner) : IActualUsageCostCalculator
    {
        public int CallCount { get; private set; }
        public Exception? Failure { get; init; }

        public UsageCostRecord Calculate(TokenUsageRecord usage, DateTimeOffset calculatedAt)
        {
            CallCount++;
            if (Failure is not null)
            {
                throw Failure;
            }

            return inner.Calculate(usage, calculatedAt);
        }
    }

    private sealed class ResolutionCatalog(PricingResolutionStatus status) : IModelPricingCatalog
    {
        public ModelPricing? Find(string provider, string model, string processingTier, DateTimeOffset effectiveAt) => null;

        public ModelPricingResolution Resolve(ModelPricingQuery? query) => new(status);

        public ModelPricingResolution FindSnapshot(Guid pricingId) => new(PricingResolutionStatus.Missing);
    }
}

internal static class FinancialCostTestData
{
    public static readonly DateTimeOffset EffectiveDate =
        new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static ActualUsageCostCalculator CreateCalculator(params ModelPricingSnapshot[] snapshots) =>
        new(new InMemoryModelPricingCatalog([], snapshots.Length == 0 ? [CreateSnapshot()] : snapshots));

    public static ModelPricingSnapshot CreateSnapshot(
        string provider = "OpenAI",
        string model = "test-model",
        long minimumInputTokens = 0,
        long? maximumInputTokens = null,
        long? maximumSupportedInputTokens = null,
        decimal inputRate = 2.50m,
        decimal cachedInputRate = 0.50m,
        decimal outputRate = 10m,
        decimal cacheWriteRate = 0.125m,
        DateTimeOffset? effectiveFrom = null,
        DateTimeOffset? effectiveUntil = null,
        PricingAuthorization authorization = PricingAuthorization.ExecutionApproved,
        Guid? pricingId = null)
    {
        var effective = effectiveFrom ?? EffectiveDate;
        return new ModelPricingSnapshot(
            pricingId ?? Guid.NewGuid(), provider, model, ProcessingTiers.Standard, "Global", "USD",
            effective, effectiveUntil, null, minimumInputTokens, maximumInputTokens,
            maximumSupportedInputTokens, inputRate, cachedInputRate, outputRate,
            [new KeyValuePair<CacheWriteRetention, decimal?>(CacheWriteRetention.ThirtyMinutes, cacheWriteRate)],
            PricingBillingProfile.StandardTextTokens, PricingRegionEligibility.Supported, authorization,
            "https://example.invalid/synthetic", effective.AddDays(-2), "SyntheticTestApprover",
            effective.AddDays(-1), "SYNTHETIC-APPROVAL");
    }

    public static TokenUsageRecord CreateUsage(
        long input = 1000,
        long output = 500,
        long cached = 200,
        long cacheWrite = 0,
        string provider = "OpenAI",
        string model = "test-model",
        DateTimeOffset? startedAt = null,
        bool isStreaming = false,
        BillingEvidenceStatus streamingTerminalStatus = BillingEvidenceStatus.Unavailable)
    {
        var requestId = Guid.NewGuid();
        var executionId = Guid.NewGuid();
        var assignmentId = Guid.NewGuid();
        var occurrence = startedAt ?? EffectiveDate.AddDays(1);
        var evidenceSource = BillingEvidenceSource.MicrosoftExtensionsAi;
        var evidence = new BillingMetadataEvidence(
            new(input, BillingEvidenceStatus.Available, evidenceSource),
            new(output, BillingEvidenceStatus.Available, evidenceSource),
            new(input + output, BillingEvidenceStatus.Available, evidenceSource),
            new(cached, BillingEvidenceStatus.Available, evidenceSource),
            new(cacheWrite, BillingEvidenceStatus.Available, BillingEvidenceSource.VerifiedRawProviderResponse),
            null,
            BillingEvidenceStatus.Available,
            streamingTerminalStatus,
            isStreaming,
            true,
            true,
            evidenceSource);

        return new TokenUsageRecord(
            requestId, executionId, assignmentId, "CTO", provider, model, model,
            input, output, input + output, cached, occurrence, occurrence.AddSeconds(1),
            TimeSpan.FromSeconds(1), UsageExecutionStatus.Completed, null, isStreaming,
            ProcessingTiers.Standard, ProcessingTiers.Standard,
            $"request-{requestId:N}", $"completion-{requestId:N}", null, cacheWrite, evidence,
            "CTO", "Global", "USD", "organization-a")
        {
            CacheWriteRetentionTokens = cacheWrite > 0
                ? new Dictionary<string, BillingTokenEvidence>
                {
                    [nameof(CacheWriteRetention.ThirtyMinutes)] = new(
                        cacheWrite, BillingEvidenceStatus.Available,
                        BillingEvidenceSource.VerifiedRawProviderResponse)
                }
                : new Dictionary<string, BillingTokenEvidence>()
        };
    }
}
