using Organization.Application.Interfaces.Financial;
using Organization.Application.Services.Financial;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;
using Organization.Infrastructure.Financial;
using System.Text.Json;
using Xunit;

namespace AgentEvaluationTests.Financial;

public sealed class EstimatedUsageCostCalculatorTests
{
    private static readonly DateTimeOffset EffectiveFrom =
        new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset RequestTime =
        new(2026, 1, 2, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset CalculationTime =
        new(2026, 2, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void EST_001_ResolvesApprovedSnapshotAndCalculatesSupportedTokenCategories()
    {
        var usage = CreateUsage();
        var catalog = CreateCatalog(CreateSnapshot());

        var result = new EstimatedUsageCostCalculator(catalog).Calculate(usage, CalculationTime);

        Assert.Equal(UsageCostStatus.Estimated, result.Status);
        Assert.Equal(0.00008m, result.InputCost);
        Assert.Equal(0.000002m, result.CachedInputCost);
        Assert.Equal(0m, result.CacheWriteCost);
        Assert.Equal(0.00025m, result.OutputCost);
        Assert.Equal(0.000332m, result.TotalCost);
        Assert.Equal(UsageCostEstimationCoverage.SupportedTokenCategories, result.EstimationMetadata!.Coverage);
        Assert.Equal(usage.ActualModel, result.Model);
        Assert.Equal(usage.ActualModel, result.EstimationMetadata.PricingModel);
        Assert.Equal(usage.ActualProcessingTier, result.PricingProcessingTier);
        Assert.Equal(usage.RequestId, result.RequestId);
        Assert.Equal(usage.ExecutionId, result.ExecutionId);
        Assert.Equal(usage.AssignmentId, result.AssignmentId);
        Assert.Equal(usage.AgentName, result.AgentName);
        Assert.Equal(usage.Provider, result.Provider);
        Assert.Equal(usage.RequestedModel, result.RequestedModel);
        Assert.Equal(usage.StartedAt, result.RequestOccurredAt);
        Assert.Equal(usage.MetadataEvidence, result.BillingEvidence);
        Assert.True(result.EstimationMetadata.Assumptions.HasFlag(
            UsageCostEstimationAssumption.AdditionalBillingDimensionsUnresolved));
        Assert.True(FinancialUsageCostRecordValidator.TryValidate(result, out _));
    }

    [Fact]
    public void EST_002_Through_EST_016_RejectsInvalidOrContradictoryRecordedUsage()
    {
        var calculator = CreateCalculator(CreateSnapshot());
        var valid = CreateUsage();
        Assert.Throws<ArgumentNullException>(() => calculator.Calculate(null!, CalculationTime));
        var invalidRecords = new[]
        {
            valid with { RequestId = Guid.Empty },
            valid with { StartedAt = default },
            valid with { InputTokens = -1 },
            valid with { OutputTokens = -1 },
            valid with { TotalTokens = -1 },
            valid with { CachedInputTokens = -1 },
            valid with { CacheWriteTokens = -1 },
            valid with { ReasoningTokens = -1 },
            valid with { CachedInputTokens = 1001 },
            valid with { CacheWriteTokens = 1001 },
            valid with { CachedInputTokens = 600, CacheWriteTokens = 500 },
            valid with { TotalTokens = 1 },
            valid with { ReasoningTokens = 501 },
            valid with { InputTokens = 900 },
            valid with { MetadataEvidence = valid.MetadataEvidence! with { Input = new(-1, BillingEvidenceStatus.Available, BillingEvidenceSource.MicrosoftExtensionsAi) } }
        };

        Assert.All(invalidRecords, usage =>
        {
            var result = calculator.Calculate(usage, CalculationTime);
            Assert.Equal(UsageCostStatus.InvalidUsage, result.Status);
            Assert.Null(result.TotalCost);
        });
        Assert.Equal(UsageCostStatus.InvalidUsage,
            calculator.Calculate(valid, default).Status);
        Assert.Equal(UsageCostStatus.IncompleteUsage,
            calculator.Calculate(valid with { InputTokens = null }, CalculationTime).Status);
        Assert.Equal(UsageCostStatus.IncompleteUsage,
            calculator.Calculate(valid with { OutputTokens = null }, CalculationTime).Status);
        Assert.Equal(UsageCostStatus.IncompleteUsage,
            calculator.Calculate(valid with { Provider = " " }, CalculationTime).Status);
        var explicitCachedZero = calculator.Calculate(valid with
        {
            CachedInputTokens = 0,
            MetadataEvidence = valid.MetadataEvidence! with
            {
                CachedInput = new(0, BillingEvidenceStatus.Available, BillingEvidenceSource.MicrosoftExtensionsAi)
            }
        }, CalculationTime);
        Assert.Equal(UsageCostStatus.Estimated, explicitCachedZero.Status);
        Assert.False(explicitCachedZero.EstimationMetadata!.Assumptions.HasFlag(
            UsageCostEstimationAssumption.CachedInputPricedAtOrdinaryRate));
        var missingCachedEstimate = calculator.Calculate(valid with
        {
            CachedInputTokens = null,
            MetadataEvidence = MissingCachedInputEvidence(valid)
        }, CalculationTime);
        Assert.Equal(UsageCostStatus.Estimated, missingCachedEstimate.Status);
        Assert.True(missingCachedEstimate.EstimationMetadata!.Assumptions.HasFlag(
            UsageCostEstimationAssumption.CachedInputPricedAtOrdinaryRate));
    }

    [Fact]
    public void EST_017_Through_EST_026_UsesObservedIdentityAndRecordsRequestedIdentityAssumptions()
    {
        var snapshot = CreateSnapshot();
        var calculator = CreateCalculator(snapshot);
        var observed = calculator.Calculate(CreateUsage(), CalculationTime);
        Assert.Equal("test-model", observed.EstimationMetadata!.PricingModel);

        var observedModel = CreateCalculator(CreateSnapshot(model: "reported-model"))
            .Calculate(CreateUsage(actualModel: "reported-model", requestedModel: "test-model"), CalculationTime);
        Assert.Equal("reported-model", observedModel.Model);
        Assert.Equal("reported-model", observedModel.EstimationMetadata!.PricingModel);
        Assert.False(observedModel.EstimationMetadata.Assumptions.HasFlag(UsageCostEstimationAssumption.RequestedModelUsed));

        var modelFallback = CreateUsage(actualModel: null);
        var modelEstimate = calculator.Calculate(modelFallback, CalculationTime);
        Assert.Null(modelEstimate.Model);
        Assert.Equal("test-model", modelEstimate.RequestedModel);
        Assert.Equal("test-model", modelEstimate.EstimationMetadata!.PricingModel);
        Assert.True(modelEstimate.EstimationMetadata.Assumptions.HasFlag(UsageCostEstimationAssumption.RequestedModelUsed));

        var tierFallback = CreateUsage(actualTier: null);
        var tierEstimate = calculator.Calculate(tierFallback, CalculationTime);
        Assert.Null(tierEstimate.ActualProcessingTier);
        Assert.Equal(ProcessingTiers.Standard, tierEstimate.PricingProcessingTier);
        Assert.True(tierEstimate.EstimationMetadata!.Assumptions.HasFlag(UsageCostEstimationAssumption.RequestedProcessingTierUsed));

        var unsupportedObservedModel = calculator.Calculate(
            CreateUsage(actualModel: "other-unpriced-model", requestedModel: "test-model"), CalculationTime);
        Assert.Equal(UsageCostStatus.MissingPricing, unsupportedObservedModel.Status);
        Assert.Null(unsupportedObservedModel.TotalCost);

        var missingModel = calculator.Calculate(
            CreateUsage(actualModel: null, requestedModel: " "), CalculationTime);
        Assert.Equal(UsageCostStatus.IncompleteUsage, missingModel.Status);

        var unsupportedObservedTier = calculator.Calculate(
            CreateUsage(actualTier: "UnsupportedTier", requestedTier: ProcessingTiers.Standard), CalculationTime);
        Assert.Equal(UsageCostStatus.UnsupportedPricing, unsupportedObservedTier.Status);

        var missingTier = calculator.Calculate(
            CreateUsage(actualTier: null, requestedTier: null), CalculationTime);
        Assert.Equal(UsageCostStatus.IncompleteUsage, missingTier.Status);
    }

    [Fact]
    public void EST_027_Through_EST_033_EnforcesSnapshotAuthorizationAndNeverUsesLegacyFind()
    {
        var usage = CreateUsage();
        var executionApproved = CreateCalculator(CreateSnapshot()).Calculate(usage, CalculationTime);
        Assert.Equal(UsageCostStatus.Estimated, executionApproved.Status);

        var estimationOnly = CreateCalculator(CreateSnapshot(
            tier: ProcessingTiers.Fast,
            authorization: PricingAuthorization.EstimationOnly,
            cacheWriteRate: null)).Calculate(
                CreateUsage(requestedTier: ProcessingTiers.Fast, actualTier: ProcessingTiers.Fast), CalculationTime);
        Assert.Equal(UsageCostStatus.Estimated, estimationOnly.Status);

        var fastObservedSnapshot = CreateSnapshot(
            tier: ProcessingTiers.Fast,
            authorization: PricingAuthorization.EstimationOnly,
            cacheWriteRate: null);
        var observedFast = CreateCalculator(fastObservedSnapshot).Calculate(
            CreateUsage(requestedTier: ProcessingTiers.Standard, actualTier: ProcessingTiers.Fast), CalculationTime);
        Assert.Equal(ProcessingTiers.Fast, observedFast.PricingProcessingTier);
        Assert.False(observedFast.EstimationMetadata!.Assumptions.HasFlag(
            UsageCostEstimationAssumption.RequestedProcessingTierUsed));

        var estimationOnlyFastSnapshot = CreateSnapshot(
            tier: ProcessingTiers.Fast,
            maximumInputTokens: 272000,
            maximumSupportedInputTokens: 272000,
            authorization: PricingAuthorization.EstimationOnly,
            cacheWriteRate: null);
        var fastUsage = CreateUsage(requestedTier: ProcessingTiers.Fast, actualTier: ProcessingTiers.Fast);
        var fastAboveMaximum = CreateUsage(
            input: 272001,
            output: 500,
            total: 272501,
            cached: 200,
            requestedTier: ProcessingTiers.Fast,
            actualTier: ProcessingTiers.Fast);
        Assert.Equal(UsageCostStatus.MissingPricing,
            CreateCalculator(estimationOnlyFastSnapshot).Calculate(fastAboveMaximum, CalculationTime).Status);
        var executionAttempt = new ActualUsageCostCalculator(CreateCatalog(estimationOnlyFastSnapshot))
            .Calculate(fastUsage, CalculationTime);
        Assert.Equal(UsageCostStatus.UnauthorizedPricing, executionAttempt.Status);

        var unsupportedRegionSnapshot = CreateSnapshot(
            authorization: PricingAuthorization.EstimationOnly,
            regionEligibility: PricingRegionEligibility.Unsupported,
            cacheWriteRate: null);
        Assert.Equal(UsageCostStatus.UnsupportedPricing,
            CreateCalculator(unsupportedRegionSnapshot).Calculate(usage, CalculationTime).Status);

        foreach (var authorization in new[] { PricingAuthorization.ResearchOnly, PricingAuthorization.NotAuthorized })
        {
            var denied = CreateCalculator(CreateSnapshot(authorization: authorization))
                .Calculate(usage, CalculationTime);
            Assert.Equal(UsageCostStatus.UnauthorizedPricing, denied.Status);
            Assert.Null(denied.TotalCost);
        }

        var legacyOnly = new InMemoryModelPricingCatalog(
            [new ModelPricing(Guid.NewGuid(), "Mock", "test-model", "USD", 2.5m, 0.5m, 10m,
                EffectiveFrom, "legacy test price", EffectiveFrom.AddDays(-2),
                ProcessingTier: ProcessingTiers.Standard,
                ApprovedBy: "SyntheticTestApprover",
                ApprovedAt: EffectiveFrom.AddDays(-1),
                ApprovalReference: "SYNTHETIC-LEGACY-APPROVAL")]);
        var modernResult = new EstimatedUsageCostCalculator(legacyOnly).Calculate(usage, CalculationTime);
        Assert.Equal(UsageCostStatus.MissingPricing, modernResult.Status);
        Assert.Null(modernResult.PricingId);

        var ambiguousCatalog = new AmbiguousPricingCatalog(CreateCatalog(CreateSnapshot()));
        var ambiguous = new EstimatedUsageCostCalculator(ambiguousCatalog).Calculate(usage, CalculationTime);
        Assert.Equal(UsageCostStatus.AmbiguousPricing, ambiguous.Status);
        Assert.Null(ambiguous.TotalCost);
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(272000, "0.0272")]
    [InlineData(272001, "0.0544002")]
    [InlineData(922000, "0.1844")]
    public void EST_034_Through_EST_039_ResolvesInclusiveContextBands(long input, string expectedInputCost)
    {
        var shortBand = CreateSnapshot(maximumInputTokens: 272000, maximumSupportedInputTokens: 922000);
        var longBand = CreateSnapshot(
            minimumInputTokens: 272001,
            maximumInputTokens: 922000,
            maximumSupportedInputTokens: 922000,
            inputRate: 0.20m,
            cachedRate: 0.02m,
            outputRate: 0.75m,
            cacheWriteRate: 0.25m);
        var usage = CreateUsage(input: input, output: 1, cached: 0, cacheWrite: 0, total: input + 1);

        var result = CreateCalculator(shortBand, longBand).Calculate(usage, CalculationTime);

        Assert.Equal(UsageCostStatus.Estimated, result.Status);
        Assert.Equal(decimal.Parse(expectedInputCost, System.Globalization.CultureInfo.InvariantCulture), result.InputCost);
        Assert.Equal(input <= 272000 ? shortBand.PricingId : longBand.PricingId, result.PricingId);
    }

    [Fact]
    public void EST_038_Through_EST_044_RejectsOutOfRangeContextAndRetainsHistoricalSnapshotIdentity()
    {
        var first = CreateSnapshot(effectiveUntil: new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero));
        var second = CreateSnapshot(effectiveFrom: new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero));
        var catalog = CreateCatalog(first, second);
        var calculator = new EstimatedUsageCostCalculator(catalog);

        var historical = calculator.Calculate(CreateUsage(), CalculationTime);
        var recalculatedLater = calculator.Calculate(CreateUsage(), CalculationTime.AddYears(10));
        Assert.Equal(first.PricingId, historical.PricingId);
        Assert.Equal(historical.PricingId, recalculatedLater.PricingId);

        var aboveMaximum = calculator.Calculate(CreateUsage(input: 922001, output: 1, total: 922002), CalculationTime);
        Assert.Equal(UsageCostStatus.MissingPricing, aboveMaximum.Status);
        Assert.Null(aboveMaximum.TotalCost);

        var unsupportedRegion = calculator.Calculate(CreateUsage(region: "Unsupported"), CalculationTime);
        Assert.Equal(UsageCostStatus.MissingPricing, unsupportedRegion.Status);
        var unsupportedCurrency = calculator.Calculate(CreateUsage(currency: "EUR"), CalculationTime);
        Assert.Equal(UsageCostStatus.UnsupportedPricing, unsupportedCurrency.Status);

        var boundary = calculator.Calculate(
            CreateUsage(startedAt: second.EffectiveFrom, input: 100, output: 1, cached: 0, total: 101), CalculationTime);
        Assert.True(boundary.Status == UsageCostStatus.Estimated, boundary.Reason);
        Assert.Equal(second.PricingId, boundary.PricingId);
    }

    [Fact]
    public void EST_045_Through_EST_066_ComputesCacheWriteAndExplicitlyLimitsUnknownCategories()
    {
        var calculator = CreateCalculator(CreateSnapshot());
        var positiveCacheWrite = CreateUsage(input: 1000, output: 500, cached: 200, cacheWrite: 100, total: 1500) with
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
            {
                [nameof(CacheWriteRetention.ThirtyMinutes)] = new(100, BillingEvidenceStatus.Available,
                    BillingEvidenceSource.VerifiedRawProviderResponse)
            },
            MetadataEvidence = CreateEvidence(1000, 500, 1500, 200, 100)
        };
        var cacheWriteEstimate = calculator.Calculate(positiveCacheWrite, CalculationTime);
        Assert.Equal(0.00007m, cacheWriteEstimate.InputCost);
        Assert.Equal(0.000002m, cacheWriteEstimate.CachedInputCost);
        Assert.Equal(0.0000125m, cacheWriteEstimate.CacheWriteCost);
        Assert.Equal(0.00025m, cacheWriteEstimate.OutputCost);
        Assert.Equal(0.0003345m, cacheWriteEstimate.TotalCost);
        Assert.Equal(positiveCacheWrite.CacheWriteRetentionTokens, cacheWriteEstimate.CacheWriteRetentionTokens);

        var withReasoning = CreateUsage(reasoning: 100) with
        {
            MetadataEvidence = CreateEvidence(1000, 500, 1500, 200, 0, 100)
        };
        var withoutReasoning = CreateUsage();
        Assert.Equal(
            calculator.Calculate(withoutReasoning, CalculationTime).TotalCost,
            calculator.Calculate(withReasoning, CalculationTime).TotalCost);

        var missingRetention = positiveCacheWrite with
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>()
        };
        Assert.Equal(UsageCostStatus.UnsupportedBillingEvidence,
            calculator.Calculate(missingRetention, CalculationTime).Status);
        Assert.Null(calculator.Calculate(missingRetention, CalculationTime).TotalCost);

        var missingCacheWrite = CreateUsage(cacheWrite: null) with
        {
            MetadataEvidence = CreateEvidence(1000, 500, 1500, 200, null)
        };
        var limited = calculator.Calculate(missingCacheWrite, CalculationTime);
        Assert.Equal(UsageCostEstimationCoverage.LimitedTokenDerived, limited.EstimationMetadata!.Coverage);
        Assert.True(limited.EstimationMetadata.Assumptions.HasFlag(UsageCostEstimationAssumption.CacheWriteUsageUnavailable));
        Assert.Null(limited.CacheWriteCost);
        Assert.Equal(0.000332m, limited.TotalCost);

        var unsupportedCacheWrite = missingCacheWrite with
        {
            MetadataEvidence = missingCacheWrite.MetadataEvidence! with
            {
                CacheWrite = new(null, BillingEvidenceStatus.Unsupported, BillingEvidenceSource.Unavailable)
            }
        };
        var unsupportedCacheWriteEstimate = calculator.Calculate(unsupportedCacheWrite, CalculationTime);
        Assert.Equal(UsageCostStatus.Estimated, unsupportedCacheWriteEstimate.Status);
        Assert.Equal(UsageCostEstimationCoverage.LimitedTokenDerived,
            unsupportedCacheWriteEstimate.EstimationMetadata!.Coverage);
        Assert.True(unsupportedCacheWriteEstimate.EstimationMetadata.Assumptions.HasFlag(
            UsageCostEstimationAssumption.CacheWriteUsageUnavailable));

        var missingCached = CreateUsage(cached: null) with
        {
            MetadataEvidence = CreateEvidence(1000, 500, 1500, null, 0)
        };
        var assumedOrdinary = calculator.Calculate(missingCached, CalculationTime);
        Assert.Equal(0.00035m, assumedOrdinary.TotalCost);
        Assert.True(assumedOrdinary.EstimationMetadata!.Assumptions.HasFlag(
            UsageCostEstimationAssumption.CachedInputPricedAtOrdinaryRate));
        Assert.Null(assumedOrdinary.BillingEvidence!.CachedInput!.Value);

        var explicitZero = calculator.Calculate(CreateUsage(input: 0, output: 0, cached: 0, cacheWrite: 0, total: 0), CalculationTime);
        Assert.Equal(UsageCostStatus.Estimated, explicitZero.Status);
        Assert.Equal(0m, explicitZero.TotalCost);
        Assert.NotEqual(UsageCostStatus.KnownZero, explicitZero.Status);

        foreach (var executionStatus in new[] { UsageExecutionStatus.Failed, UsageExecutionStatus.Cancelled })
        {
            var incompleteExecution = calculator.Calculate(CreateUsage() with { Status = executionStatus }, CalculationTime);
            Assert.Equal(UsageCostStatus.Estimated, incompleteExecution.Status);
            Assert.Equal(UsageCostEstimationCoverage.LimitedTokenDerived, incompleteExecution.EstimationMetadata!.Coverage);
            Assert.True(incompleteExecution.EstimationMetadata.Assumptions.HasFlag(
                UsageCostEstimationAssumption.RecordedUsageMayBeIncomplete));
        }

        var twelveHour = positiveCacheWrite with
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
            {
                [nameof(CacheWriteRetention.TwelveHours)] = new(100, BillingEvidenceStatus.Available,
                    BillingEvidenceSource.VerifiedRawProviderResponse)
            }
        };
        Assert.Equal(UsageCostStatus.UnauthorizedPricing,
            calculator.Calculate(twelveHour, CalculationTime).Status);

        var negativeRetention = positiveCacheWrite with
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
            {
                [nameof(CacheWriteRetention.ThirtyMinutes)] = new(-100, BillingEvidenceStatus.Available,
                    BillingEvidenceSource.VerifiedRawProviderResponse)
            }
        };
        Assert.Equal(UsageCostStatus.InvalidUsage,
            calculator.Calculate(negativeRetention, CalculationTime).Status);

        var precision = CreateCalculator(CreateSnapshot(inputRate: 0.123456789012m))
            .Calculate(CreateUsage(input: 1, output: 0, cached: 0, cacheWrite: 0, total: 1), CalculationTime);
        Assert.Equal(0.000000123456789012m, precision.InputCost);

        var overflowingCalculator = CreateCalculator(CreateSnapshot(inputRate: decimal.MaxValue));
        var overflow = overflowingCalculator.Calculate(
            CreateUsage(input: 2, output: 0, cached: 0, cacheWrite: 0, total: 2), CalculationTime);
        Assert.Equal(UsageCostStatus.ArithmeticOverflow, overflow.Status);
        Assert.Null(overflow.TotalCost);
    }

    [Fact]
    public void FIA_EVIDENCE_RejectsContradictoryTokenEvidenceAcrossAllCategories()
    {
        var calculator = CreateCalculator(CreateSnapshot());
        var usage = CreateUsage(reasoning: 100);
        var categories = new[] { "Input", "Output", "Total", "CachedInput", "CacheWrite", "Reasoning" };
        var unavailableStates = new[]
        {
            BillingEvidenceStatus.Missing,
            BillingEvidenceStatus.ExplicitNull,
            BillingEvidenceStatus.Unavailable,
            BillingEvidenceStatus.Unsupported,
            BillingEvidenceStatus.Ambiguous,
            BillingEvidenceStatus.Invalid,
            BillingEvidenceStatus.Inconsistent
        };

        foreach (var category in categories)
        {
            var recorded = GetRecordedCount(usage, category)!.Value;
            var currentEvidence = GetTokenEvidence(usage.MetadataEvidence!, category)!;
            var contradictory = new List<TokenUsageRecord>
            {
                WithTokenEvidence(usage, category,
                    new(recorded + 1, BillingEvidenceStatus.Available, currentEvidence.Source)),
                WithTokenEvidence(usage, category,
                    new(null, BillingEvidenceStatus.Available, currentEvidence.Source)),
                WithTokenEvidence(usage, category,
                    new(-1, BillingEvidenceStatus.Available, currentEvidence.Source)),
                WithRecordedCount(usage, category, null)
            };
            contradictory.AddRange(unavailableStates.Select(state =>
                WithTokenEvidence(usage, category,
                    new(null, state, BillingEvidenceSource.MicrosoftExtensionsAi))));
            contradictory.Add(WithTokenEvidence(usage, category,
                new(recorded, (BillingEvidenceStatus)999, currentEvidence.Source)));
            contradictory.Add(WithTokenEvidence(usage, category,
                new(recorded, BillingEvidenceStatus.Available, (BillingEvidenceSource)999)));

            Assert.All(contradictory, candidate =>
            {
                var result = calculator.Calculate(candidate, CalculationTime);
                Assert.NotEqual(UsageCostStatus.Estimated, result.Status);
                Assert.Null(result.TotalCost);
            });
        }

        foreach (var category in categories.Where(category => category != "CacheWrite"))
        {
            var recordedWithoutItem = WithTokenEvidence(usage, category, null);
            var result = calculator.Calculate(recordedWithoutItem, CalculationTime);
            Assert.Equal(UsageCostStatus.Estimated, result.Status);
            Assert.Null(GetTokenEvidence(result.BillingEvidence!, category));
            if (category == "CachedInput")
            {
                Assert.True(result.EstimationMetadata!.Assumptions.HasFlag(
                    UsageCostEstimationAssumption.CachedInputPricedAtOrdinaryRate));
            }
        }

        var explicitZero = calculator.Calculate(
            CreateUsage(input: 0, output: 0, total: 0, cached: 0, cacheWrite: 0, reasoning: 0),
            CalculationTime);
        Assert.Equal(UsageCostStatus.Estimated, explicitZero.Status);
        Assert.Equal(0m, explicitZero.TotalCost);

        var incomplete = CreateUsage(total: null, cached: null, cacheWrite: null) with
        {
            MetadataEvidence = CreateUsage().MetadataEvidence! with
            {
                Total = new(null, BillingEvidenceStatus.Unavailable, BillingEvidenceSource.MicrosoftExtensionsAi),
                CachedInput = new(null, BillingEvidenceStatus.Missing, BillingEvidenceSource.MicrosoftExtensionsAi),
                CacheWrite = new(null, BillingEvidenceStatus.Unsupported, BillingEvidenceSource.Unavailable),
                Reasoning = new(null, BillingEvidenceStatus.Unavailable, BillingEvidenceSource.MicrosoftExtensionsAi)
            }
        };
        var qualifiedMissing = calculator.Calculate(incomplete, CalculationTime);
        Assert.Equal(UsageCostStatus.Estimated, qualifiedMissing.Status);
        Assert.True(qualifiedMissing.EstimationMetadata!.Assumptions.HasFlag(
            UsageCostEstimationAssumption.CachedInputPricedAtOrdinaryRate));
        Assert.True(qualifiedMissing.EstimationMetadata.Assumptions.HasFlag(
            UsageCostEstimationAssumption.CacheWriteUsageUnavailable));

        var noMetadata = calculator.Calculate(
            CreateUsage(cacheWrite: null) with { MetadataEvidence = null }, CalculationTime);
        Assert.Equal(UsageCostStatus.Estimated, noMetadata.Status);
        Assert.Equal(UsageCostEstimationCoverage.LimitedTokenDerived, noMetadata.EstimationMetadata!.Coverage);
    }

    [Fact]
    public void FIA_EVIDENCE_ValidatesMetadataSourcesAndStreamingStatusConsistency()
    {
        var calculator = CreateCalculator(CreateSnapshot());
        var usage = CreateUsage();
        var evidence = usage.MetadataEvidence!;
        var unavailableMetadataWithRecordedUsage = usage with
        {
            MetadataEvidence = evidence with
            {
                Input = null,
                Output = null,
                Total = null,
                CachedInput = null,
                CacheWrite = null,
                Reasoning = null,
                MetadataStatus = BillingEvidenceStatus.Unavailable,
                ProviderUsageObserved = true
            }
        };
        var rejected = new[]
        {
            usage with { MetadataEvidence = evidence with { MetadataStatus = BillingEvidenceStatus.Missing } },
            usage with { MetadataEvidence = evidence with { MetadataStatus = BillingEvidenceStatus.ExplicitNull } },
            usage with { MetadataEvidence = evidence with { MetadataStatus = BillingEvidenceStatus.Unavailable } },
            usage with { MetadataEvidence = evidence with { MetadataStatus = BillingEvidenceStatus.Unsupported } },
            usage with { MetadataEvidence = evidence with { MetadataStatus = BillingEvidenceStatus.Invalid } },
            usage with { MetadataEvidence = evidence with { MetadataStatus = BillingEvidenceStatus.Inconsistent } },
            usage with { MetadataEvidence = evidence with { MetadataStatus = BillingEvidenceStatus.Ambiguous } },
            usage with { MetadataEvidence = evidence with { MetadataStatus = (BillingEvidenceStatus)999 } },
            usage with { MetadataEvidence = evidence with { Source = BillingEvidenceSource.Unavailable } },
            usage with { MetadataEvidence = evidence with { Source = BillingEvidenceSource.VerifiedResponseHeader } },
            usage with { MetadataEvidence = evidence with { Source = (BillingEvidenceSource)999 } },
            usage with { MetadataEvidence = evidence with { ProviderUsageObserved = false } },
            usage with { MetadataEvidence = evidence with { ProviderUsageObserved = null } },
            unavailableMetadataWithRecordedUsage,
            usage with { IsStreaming = true, MetadataEvidence = evidence with { StreamingTerminalStatus = BillingEvidenceStatus.Ambiguous } },
            usage with { IsStreaming = true, MetadataEvidence = evidence with { StreamingTerminalStatus = BillingEvidenceStatus.Unsupported } },
            usage with { IsStreaming = true, MetadataEvidence = evidence with { StreamingTerminalStatus = BillingEvidenceStatus.Invalid } },
            usage with { IsStreaming = true, MetadataEvidence = evidence with { StreamCompletedSuccessfully = false } }
        };

        Assert.All(rejected, candidate =>
        {
            var result = calculator.Calculate(candidate, CalculationTime);
            Assert.NotEqual(UsageCostStatus.Estimated, result.Status);
            Assert.Null(result.TotalCost);
        });

        var unavailableTerminal = calculator.Calculate(usage with
        {
            IsStreaming = true,
            MetadataEvidence = evidence with
            {
                StreamingTerminalStatus = BillingEvidenceStatus.Unavailable,
                StreamCompletedSuccessfully = true
            }
        }, CalculationTime);
        Assert.Equal(UsageCostStatus.Estimated, unavailableTerminal.Status);
        Assert.Equal(UsageCostEstimationCoverage.LimitedTokenDerived,
            unavailableTerminal.EstimationMetadata!.Coverage);
        Assert.True(unavailableTerminal.EstimationMetadata.Assumptions.HasFlag(
            UsageCostEstimationAssumption.StreamingTerminalBillingUnavailable));
    }

    [Fact]
    public void FIA_CACHE_PositiveCacheWriteRequiresQualifyingOverallEvidence()
    {
        var calculator = CreateCalculator(CreateSnapshot());
        var usage = CreateUsage(input: 1000, output: 500, cached: 200, cacheWrite: 100, total: 1500) with
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
            {
                [nameof(CacheWriteRetention.ThirtyMinutes)] = new(100, BillingEvidenceStatus.Available,
                    BillingEvidenceSource.VerifiedRawProviderResponse)
            }
        };
        var metadata = usage.MetadataEvidence!;
        var missingMetadata = usage with { MetadataEvidence = null };
        var missingCacheWriteItem = usage with
        {
            MetadataEvidence = metadata with { CacheWrite = null }
        };
        var unavailableCacheWrite = usage with
        {
            MetadataEvidence = metadata with
            {
                CacheWrite = new(null, BillingEvidenceStatus.Unavailable, BillingEvidenceSource.Unavailable)
            }
        };
        var wrongOverallSource = usage with
        {
            MetadataEvidence = metadata with
            {
                CacheWrite = new(100, BillingEvidenceStatus.Available, BillingEvidenceSource.MicrosoftExtensionsAi)
            }
        };
        var mismatchedOverallCount = usage with
        {
            MetadataEvidence = metadata with
            {
                CacheWrite = new(99, BillingEvidenceStatus.Available, BillingEvidenceSource.VerifiedRawProviderResponse)
            }
        };
        var mismatchedRetention = usage with
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
            {
                [nameof(CacheWriteRetention.ThirtyMinutes)] = new(99, BillingEvidenceStatus.Available,
                    BillingEvidenceSource.VerifiedRawProviderResponse)
            }
        };
        var unavailableRetention = usage with
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
            {
                [nameof(CacheWriteRetention.ThirtyMinutes)] = new(null, BillingEvidenceStatus.Unavailable,
                    BillingEvidenceSource.VerifiedRawProviderResponse)
            }
        };
        var unsupportedRetentionName = usage with
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
            {
                ["OtherRetention"] = new(100, BillingEvidenceStatus.Available,
                    BillingEvidenceSource.VerifiedRawProviderResponse)
            }
        };
        var noRetention = usage with { CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>() };
        var missingEvidenceForExplicitZero = CreateUsage(cacheWrite: 0) with
        {
            MetadataEvidence = CreateEvidence(1000, 500, 1500, 200, null)
        };
        var absentEvidenceItemForRecordedZero = CreateUsage(cacheWrite: 0) with
        {
            MetadataEvidence = CreateEvidence(1000, 500, 1500, 200, 0) with { CacheWrite = null }
        };
        var zeroWithPositiveRetention = CreateUsage(cacheWrite: 0) with
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
            {
                [nameof(CacheWriteRetention.ThirtyMinutes)] = new(100, BillingEvidenceStatus.Available,
                    BillingEvidenceSource.VerifiedRawProviderResponse)
            }
        };
        var unavailableOverallWithPositiveRetention = CreateUsage(cacheWrite: null) with
        {
            MetadataEvidence = CreateEvidence(1000, 500, 1500, 200, null),
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
            {
                [nameof(CacheWriteRetention.ThirtyMinutes)] = new(100, BillingEvidenceStatus.Available,
                    BillingEvidenceSource.VerifiedRawProviderResponse)
            }
        };
        var cases = new[]
        {
            missingMetadata, missingCacheWriteItem, unavailableCacheWrite, wrongOverallSource,
            mismatchedOverallCount, mismatchedRetention, unavailableRetention, unsupportedRetentionName,
            noRetention, missingEvidenceForExplicitZero, zeroWithPositiveRetention,
            unavailableOverallWithPositiveRetention
        };

        Assert.All(cases, candidate =>
        {
            var result = calculator.Calculate(candidate, CalculationTime);
            Assert.NotEqual(UsageCostStatus.Estimated, result.Status);
            Assert.Null(result.TotalCost);
        });

        var recordedZero = calculator.Calculate(absentEvidenceItemForRecordedZero, CalculationTime);
        Assert.Equal(UsageCostStatus.Estimated, recordedZero.Status);
        Assert.Equal(0m, recordedZero.CacheWriteCost);
        Assert.Null(recordedZero.BillingEvidence!.CacheWrite);

        var missingRetentionRate = CreateCalculator(CreateSnapshot(
                cacheWriteRate: null,
                authorization: PricingAuthorization.EstimationOnly))
            .Calculate(usage, CalculationTime);
        Assert.Equal(UsageCostStatus.UnsupportedPricing, missingRetentionRate.Status);
        Assert.Null(missingRetentionRate.TotalCost);
    }

    [Fact]
    public void EST_067_Through_EST_090_PreservesAndVerifiesModernEstimateProvenance()
    {
        var usage = CreateUsage() with { OrganizationIdentity = null, EmployeeIdentity = "employee-7" };
        var catalog = CreateCatalog(CreateSnapshot());
        var calculator = new EstimatedUsageCostCalculator(catalog);
        var result = calculator.Calculate(usage, CalculationTime);

        Assert.Null(result.OrganizationIdentity);
        Assert.Equal("employee-7", result.EmployeeIdentity);
        Assert.Equal(usage.MetadataEvidence, result.BillingEvidence);
        Assert.True(FinancialUsageCostRecordValidator.IsModernEstimateProvenanceVerified(usage, result, calculator));

        var alteredAmount = result with
        {
            InputCost = result.InputCost!.Value + 1m,
            TotalCost = result.TotalCost!.Value + 1m
        };
        Assert.True(FinancialUsageCostRecordValidator.TryValidate(alteredAmount, out _));
        Assert.False(FinancialUsageCostRecordValidator.IsModernEstimateProvenanceVerified(usage, alteredAmount, calculator));

        var alteredPricing = result with { PricingId = Guid.NewGuid() };
        Assert.False(FinancialUsageCostRecordValidator.IsModernEstimateProvenanceVerified(usage, alteredPricing, calculator));

        var alteredAssumptions = result with
        {
            EstimationMetadata = result.EstimationMetadata! with
            {
                Assumptions = UsageCostEstimationAssumption.RequestedModelUsed
            }
        };
        Assert.False(FinancialUsageCostRecordValidator.IsModernEstimateProvenanceVerified(usage, alteredAssumptions, calculator));

        var identicalCatalog = CreateCatalog(catalog.FindSnapshot(result.PricingId!.Value).Snapshot!);
        var independentCalculator = new EstimatedUsageCostCalculator(identicalCatalog);
        Assert.True(result.IsFinanciallyEquivalentTo(independentCalculator.Calculate(usage, CalculationTime)));
        Assert.False(result.IsFinanciallyEquivalentTo(result with
        {
            EstimationMetadata = result.EstimationMetadata! with
            {
                Coverage = UsageCostEstimationCoverage.LimitedTokenDerived
            }
        }));

        var legacyPrice = new ModelPricing(
            Guid.NewGuid(), "Mock", "test-model", "USD", 2.5m, 0.5m, 10m,
            EffectiveFrom, "legacy test price", EffectiveFrom.AddDays(-2),
            ProcessingTier: ProcessingTiers.Standard,
            ApprovedBy: "SyntheticTestApprover",
            ApprovedAt: EffectiveFrom.AddDays(-1),
            ApprovalReference: "SYNTHETIC-LEGACY-APPROVAL");
        var legacy = new UsageCostCalculator(new InMemoryModelPricingCatalog([legacyPrice]))
            .Calculate(usage);
        Assert.Equal(UsageCostStatus.Estimated, legacy.Status);
        Assert.Null(legacy.EstimationMetadata);
        Assert.False(FinancialUsageCostRecordValidator.IsModernEstimateProvenanceVerified(usage, legacy, calculator));
    }

    [Fact]
    public void FIA_PROVENANCE_ReplaysEverySupportedEstimationScenario()
    {
        var standardSnapshot = CreateSnapshot();
        var calculator = CreateCalculator(standardSnapshot);
        var complete = CreateUsage();
        var missingCached = CreateUsage(cached: null) with
        {
            MetadataEvidence = MissingCachedInputEvidence(CreateUsage(cached: null))
        };
        var omittedCachedEvidence = CreateUsage() with
        {
            MetadataEvidence = CreateUsage().MetadataEvidence! with { CachedInput = null }
        };
        var missingCacheWrite = CreateUsage(cacheWrite: null) with
        {
            MetadataEvidence = CreateEvidence(1000, 500, 1500, 200, null)
        };
        var unsupportedCacheWrite = missingCacheWrite with
        {
            MetadataEvidence = missingCacheWrite.MetadataEvidence! with
            {
                CacheWrite = new(null, BillingEvidenceStatus.Unsupported, BillingEvidenceSource.Unavailable)
            }
        };
        var cacheWrite = CreateUsage(input: 1000, output: 500, cached: 200, cacheWrite: 100, total: 1500) with
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
            {
                [nameof(CacheWriteRetention.ThirtyMinutes)] = new(100, BillingEvidenceStatus.Available,
                    BillingEvidenceSource.VerifiedRawProviderResponse)
            }
        };
        var incompleteStreaming = complete with
        {
            IsStreaming = true,
            MetadataEvidence = complete.MetadataEvidence! with
            {
                StreamingTerminalStatus = BillingEvidenceStatus.Unavailable
            }
        };
        var zero = CreateUsage(input: 0, output: 0, total: 0, cached: 0, cacheWrite: 0);
        var estimationOnlySnapshot = CreateSnapshot(
            tier: ProcessingTiers.Fast,
            cacheWriteRate: null,
            authorization: PricingAuthorization.EstimationOnly);
        var estimationOnlyCalculator = CreateCalculator(estimationOnlySnapshot);
        var historicalSnapshot = CreateSnapshot(effectiveFrom: EffectiveFrom.AddDays(-2));
        var historicalCalculator = CreateCalculator(historicalSnapshot);
        var scenarios = new (string Name, TokenUsageRecord Usage, EstimatedUsageCostCalculator Calculator)[]
        {
            ("complete", complete, calculator),
            ("no metadata", CreateUsage(cacheWrite: null) with { MetadataEvidence = null }, calculator),
            ("requested model", CreateUsage(actualModel: null), calculator),
            ("requested tier", CreateUsage(actualTier: null), calculator),
            ("unknown cached input", missingCached, calculator),
            ("omitted cached-input evidence", omittedCachedEvidence, calculator),
            ("missing cache-write", missingCacheWrite, calculator),
            ("unsupported absent cache-write", unsupportedCacheWrite, calculator),
            ("positive cache-write", cacheWrite, calculator),
            ("failed", complete with { Status = UsageExecutionStatus.Failed }, calculator),
            ("cancelled", complete with { Status = UsageExecutionStatus.Cancelled }, calculator),
            ("incomplete stream terminal", incompleteStreaming, calculator),
            ("zero", zero, calculator),
            ("estimation-only snapshot", CreateUsage(requestedTier: ProcessingTiers.Fast,
                actualTier: ProcessingTiers.Fast), estimationOnlyCalculator),
            ("historical snapshot", complete, historicalCalculator)
        };

        foreach (var (name, usage, scenarioCalculator) in scenarios)
        {
            var estimate = scenarioCalculator.Calculate(usage, CalculationTime);
            Assert.True(estimate.Status == UsageCostStatus.Estimated, $"{name}: {estimate.Reason}");
            Assert.True(FinancialUsageCostRecordValidator.TryValidate(estimate, out var reason),
                $"{name}: {reason}");
            Assert.True(FinancialUsageCostRecordValidator.IsModernEstimateProvenanceVerified(
                usage, estimate, scenarioCalculator), name);
            Assert.Contains("not an invoice charge", estimate.Reason, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void FIA_PROVENANCE_RejectsMaterialEstimateManipulationAndPropagatesReplayErrors()
    {
        var usage = CreateUsage();
        var catalog = CreateCatalog(CreateSnapshot());
        var calculator = new EstimatedUsageCostCalculator(catalog);
        var result = calculator.Calculate(usage, CalculationTime);

        var alteredConsistently = result with
        {
            InputCost = result.InputCost!.Value + 1m,
            TotalCost = result.TotalCost!.Value + 1m
        };
        Assert.True(FinancialUsageCostRecordValidator.TryValidate(alteredConsistently, out _));
        var manipulations = new[]
        {
            result with { TotalCost = result.TotalCost!.Value + 1m },
            alteredConsistently,
            result with { PricingId = Guid.NewGuid() },
            result with { EstimationMetadata = result.EstimationMetadata! with { PricingModel = "substituted-model" } },
            result with { PricingProcessingTier = ProcessingTiers.Fast },
            result with { PricingRegion = "SubstitutedRegion" },
            result with { Currency = "EUR" },
            result with { EstimationMetadata = result.EstimationMetadata! with
                { Assumptions = result.EstimationMetadata.Assumptions | UsageCostEstimationAssumption.CachedInputPricedAtOrdinaryRate } },
            result with { EstimationMetadata = result.EstimationMetadata! with
                { Assumptions = result.EstimationMetadata.Assumptions | (UsageCostEstimationAssumption)512 } },
            result with { EstimationMetadata = result.EstimationMetadata! with
                { Assumptions = result.EstimationMetadata.Assumptions & ~UsageCostEstimationAssumption.AdditionalBillingDimensionsUnresolved } },
            result with { EstimationMetadata = result.EstimationMetadata! with
                { Coverage = UsageCostEstimationCoverage.LimitedTokenDerived } },
            result with { RequestId = Guid.NewGuid() },
            result with { ExecutionId = Guid.NewGuid() },
            result with { AssignmentId = Guid.NewGuid() },
            result with { EmployeeIdentity = "other-employee" },
            result with { OrganizationIdentity = "other-organization" },
            result with { Model = "other-observed-model" },
            result with { ActualProcessingTier = ProcessingTiers.Fast },
            result with { RequestedModel = "other-requested-model" },
            result with { RequestedProcessingTier = ProcessingTiers.Fast },
            result with { BillingEvidence = result.BillingEvidence! with
                { Input = new(999, BillingEvidenceStatus.Available, BillingEvidenceSource.MicrosoftExtensionsAi) } },
            result with { CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
                { [nameof(CacheWriteRetention.ThirtyMinutes)] = new(0, BillingEvidenceStatus.Available,
                    BillingEvidenceSource.VerifiedRawProviderResponse) } },
            result with { EstimationMetadata = null },
            result with { CalculatedAt = default }
        };

        Assert.All(manipulations, altered =>
            Assert.False(FinancialUsageCostRecordValidator.IsModernEstimateProvenanceVerified(
                usage, altered, calculator)));

        var validDifferentCalculationTime = result with { CalculatedAt = CalculationTime.AddHours(1) };
        Assert.True(FinancialUsageCostRecordValidator.IsModernEstimateProvenanceVerified(
            usage, validDifferentCalculationTime, calculator));

        var unpricedCalculator = new FixedEstimatedCostCalculator(result with
        {
            Status = UsageCostStatus.Unknown,
            InputCost = null,
            CachedInputCost = null,
            CacheWriteCost = null,
            OutputCost = null,
            TotalCost = null,
            EstimationMetadata = null
        });
        Assert.False(FinancialUsageCostRecordValidator.IsModernEstimateProvenanceVerified(
            usage, result, unpricedCalculator));

        var nonEstimatedCalculator = new FixedEstimatedCostCalculator(result with
        {
            Status = UsageCostStatus.Calculated
        });
        Assert.False(FinancialUsageCostRecordValidator.IsModernEstimateProvenanceVerified(
            usage, result, nonEstimatedCalculator));

        Assert.Throws<InvalidOperationException>(() =>
            FinancialUsageCostRecordValidator.IsModernEstimateProvenanceVerified(
                usage, result, new ThrowingEstimatedCostCalculator()));
    }

    [Fact]
    public void FIA_REPRESENTATION_UnverifiedCachedCountUsesOrdinaryRateWithoutRewritingUsage()
    {
        var usage = CreateUsage(cacheWrite: null) with { MetadataEvidence = null };
        var calculator = CreateCalculator(CreateSnapshot());

        var estimate = calculator.Calculate(usage, CalculationTime);

        Assert.Equal(UsageCostStatus.Estimated, estimate.Status);
        Assert.Equal(0.0001m, estimate.InputCost);
        Assert.Equal(0m, estimate.CachedInputCost);
        Assert.Equal(0.00035m, estimate.TotalCost);
        Assert.True(estimate.EstimationMetadata!.Assumptions.HasFlag(
            UsageCostEstimationAssumption.CachedInputPricedAtOrdinaryRate));
        Assert.Null(estimate.BillingEvidence);
        Assert.Equal(200, usage.CachedInputTokens);
    }

    [Fact]
    public void FIA_REPRESENTATION_PreservesUnknownEvidenceAssumptionsAndEstimateBoundary()
    {
        var usage = CreateUsage(cached: null, cacheWrite: null, actualModel: null) with
        {
            MetadataEvidence = CreateEvidence(1000, 500, 1500, null, null)
        };
        var catalog = CreateCatalog(CreateSnapshot());
        var estimator = new EstimatedUsageCostCalculator(catalog);
        var estimate = estimator.Calculate(usage, CalculationTime);
        var json = JsonSerializer.Serialize(estimate);
        var roundTripped = JsonSerializer.Deserialize<UsageCostRecord>(json);

        Assert.NotNull(roundTripped);
        Assert.True(estimate.IsFinanciallyEquivalentTo(roundTripped));
        Assert.Null(roundTripped.BillingEvidence!.CachedInput!.Value);
        Assert.Null(roundTripped.BillingEvidence.CacheWrite!.Value);
        Assert.Null(roundTripped.CacheWriteCost);
        Assert.True(roundTripped.EstimationMetadata!.Assumptions.HasFlag(
            UsageCostEstimationAssumption.CachedInputPricedAtOrdinaryRate));
        Assert.True(roundTripped.EstimationMetadata.Assumptions.HasFlag(
            UsageCostEstimationAssumption.CacheWriteUsageUnavailable));
        Assert.Equal(UsageCostEstimationCoverage.LimitedTokenDerived, roundTripped.EstimationMetadata.Coverage);
        Assert.Equal(UsageCostStatus.Estimated, roundTripped.Status);
        Assert.Null(roundTripped.Model);
        Assert.Equal(usage.RequestedModel, roundTripped.EstimationMetadata.PricingModel);

        var aggregate = new UsageCostAggregator(new ActualUsageCostCalculator(catalog)).Aggregate(
            new UsageCostAggregationQuery(), [usage], [estimate]);
        Assert.Equal(0, aggregate.CalculatedRequestCount);
        Assert.Equal(1, aggregate.EstimatedRequestCount);
        Assert.Null(Assert.Single(aggregate.CurrencyTotals).CalculatedSubtotal);
        Assert.Equal(estimate.TotalCost, Assert.Single(aggregate.CurrencyTotals).EstimatedSubtotal);
        Assert.False(aggregate.CompleteFinancialExposureKnown);
        Assert.True(FinancialUsageCostRecordValidator.IsModernEstimateProvenanceVerified(
            usage, estimate, estimator));
    }

    private sealed class FixedEstimatedCostCalculator(UsageCostRecord result) : IEstimatedUsageCostCalculator
    {
        public UsageCostRecord Calculate(TokenUsageRecord usage, DateTimeOffset calculatedAt) => result;
    }

    private sealed class ThrowingEstimatedCostCalculator : IEstimatedUsageCostCalculator
    {
        public UsageCostRecord Calculate(TokenUsageRecord usage, DateTimeOffset calculatedAt) =>
            throw new InvalidOperationException("synthetic replay failure");
    }

    private sealed class AmbiguousPricingCatalog(IModelPricingCatalog inner) : IModelPricingCatalog
    {
        public ModelPricing? Find(string provider, string model, string processingTier, DateTimeOffset effectiveAt) =>
            throw new InvalidOperationException("Modern estimator must not use legacy pricing lookup.");

        public ModelPricingResolution Resolve(ModelPricingQuery? query) =>
            new(PricingResolutionStatus.Ambiguous);

        public ModelPricingResolution FindSnapshot(Guid pricingId) => inner.FindSnapshot(pricingId);
    }

    private static EstimatedUsageCostCalculator CreateCalculator(params ModelPricingSnapshot[] snapshots) =>
        new(CreateCatalog(snapshots));

    private static IModelPricingCatalog CreateCatalog(params ModelPricingSnapshot[] snapshots) =>
        new InMemoryModelPricingCatalog(Array.Empty<ModelPricing>(), snapshots);

    private static ModelPricingSnapshot CreateSnapshot(
        Guid? pricingId = null,
        string model = "test-model",
        string tier = ProcessingTiers.Standard,
        string region = "Global",
        string currency = "USD",
        DateTimeOffset? effectiveFrom = null,
        DateTimeOffset? effectiveUntil = null,
        long minimumInputTokens = 0,
        long maximumInputTokens = 922000,
        long maximumSupportedInputTokens = 922000,
        decimal inputRate = 0.10m,
        decimal? cachedRate = 0.01m,
        decimal outputRate = 0.50m,
        decimal? cacheWriteRate = 0.125m,
        PricingAuthorization authorization = PricingAuthorization.ExecutionApproved,
        PricingRegionEligibility regionEligibility = PricingRegionEligibility.Supported)
    {
        var effective = effectiveFrom ?? EffectiveFrom;
        var cacheWritePrices = cacheWriteRate.HasValue
            ? new[] { new KeyValuePair<CacheWriteRetention, decimal?>(CacheWriteRetention.ThirtyMinutes, cacheWriteRate) }
            : Array.Empty<KeyValuePair<CacheWriteRetention, decimal?>>();
        return new ModelPricingSnapshot(
            pricingId ?? Guid.NewGuid(),
            "Mock",
            model,
            tier,
            region,
            currency,
            effective,
            effectiveUntil,
            null,
            minimumInputTokens,
            maximumInputTokens,
            maximumSupportedInputTokens,
            inputRate,
            cachedRate,
            outputRate,
            cacheWritePrices,
            PricingBillingProfile.StandardTextTokens,
            regionEligibility,
            authorization,
            "Synthetic approved pricing fixture",
            effective.AddDays(-2),
            "SyntheticTestApprover",
            effective.AddDays(-1),
            "SYNTHETIC-ESTIMATE-APPROVAL");
    }

    private static TokenUsageRecord CreateUsage(
        long? input = 1000,
        long? output = 500,
        long? total = 1500,
        long? cached = 200,
        long? cacheWrite = 0,
        long? reasoning = null,
        string? actualModel = "test-model",
        string requestedModel = "test-model",
        string? requestedTier = ProcessingTiers.Standard,
        string? actualTier = ProcessingTiers.Standard,
        string region = "Global",
        string currency = "USD",
        DateTimeOffset? startedAt = null)
    {
        var requestTime = startedAt ?? RequestTime;
        var usage = new TokenUsageRecord(
            Guid.Parse("e043e0e0-c700-42cb-9201-6bf0d48478fb"),
            Guid.Parse("bd0f04bb-d29b-4d63-b08a-60d4b4198a1b"),
            null,
            "AgentA",
            "Mock",
            requestedModel,
            actualModel,
            input,
            output,
            total,
            cached,
            requestTime,
            requestTime.AddSeconds(1),
            TimeSpan.FromSeconds(1),
            UsageExecutionStatus.Completed,
            null,
            false,
            requestedTier,
            actualTier,
            "provider-request-1",
            "provider-completion-1",
            reasoning,
            cacheWrite,
            CreateEvidence(input, output, total, cached, cacheWrite, reasoning),
            "employee-default",
            region,
            currency,
            "org-alpha");
        return usage;
    }

    private static BillingMetadataEvidence CreateEvidence(
        long? input,
        long? output,
        long? total,
        long? cached,
        long? cacheWrite,
        long? reasoning = null) =>
        new(
            EvidenceFor(input),
            EvidenceFor(output),
            EvidenceFor(total),
            EvidenceFor(cached),
            EvidenceFor(cacheWrite, cacheWriteEvidence: true),
            EvidenceFor(reasoning),
            BillingEvidenceStatus.Available,
            BillingEvidenceStatus.Available,
            true,
            true,
            true,
            BillingEvidenceSource.MicrosoftExtensionsAi);

    private static long? GetRecordedCount(TokenUsageRecord usage, string category) =>
        category switch
        {
            "Input" => usage.InputTokens,
            "Output" => usage.OutputTokens,
            "Total" => usage.TotalTokens,
            "CachedInput" => usage.CachedInputTokens,
            "CacheWrite" => usage.CacheWriteTokens,
            "Reasoning" => usage.ReasoningTokens,
            _ => throw new ArgumentOutOfRangeException(nameof(category))
        };

    private static BillingTokenEvidence? GetTokenEvidence(BillingMetadataEvidence evidence, string category) =>
        category switch
        {
            "Input" => evidence.Input,
            "Output" => evidence.Output,
            "Total" => evidence.Total,
            "CachedInput" => evidence.CachedInput,
            "CacheWrite" => evidence.CacheWrite,
            "Reasoning" => evidence.Reasoning,
            _ => throw new ArgumentOutOfRangeException(nameof(category))
        };

    private static TokenUsageRecord WithTokenEvidence(
        TokenUsageRecord usage,
        string category,
        BillingTokenEvidence? tokenEvidence)
    {
        var metadata = usage.MetadataEvidence!;
        var updated = category switch
        {
            "Input" => metadata with { Input = tokenEvidence },
            "Output" => metadata with { Output = tokenEvidence },
            "Total" => metadata with { Total = tokenEvidence },
            "CachedInput" => metadata with { CachedInput = tokenEvidence },
            "CacheWrite" => metadata with { CacheWrite = tokenEvidence },
            "Reasoning" => metadata with { Reasoning = tokenEvidence },
            _ => throw new ArgumentOutOfRangeException(nameof(category))
        };
        return usage with { MetadataEvidence = updated };
    }

    private static TokenUsageRecord WithRecordedCount(TokenUsageRecord usage, string category, long? count) =>
        category switch
        {
            "Input" => usage with { InputTokens = count },
            "Output" => usage with { OutputTokens = count },
            "Total" => usage with { TotalTokens = count },
            "CachedInput" => usage with { CachedInputTokens = count },
            "CacheWrite" => usage with { CacheWriteTokens = count },
            "Reasoning" => usage with { ReasoningTokens = count },
            _ => throw new ArgumentOutOfRangeException(nameof(category))
        };

    private static BillingTokenEvidence EvidenceFor(long? value, bool cacheWriteEvidence = false) =>
        value.HasValue
            ? new(value.Value, BillingEvidenceStatus.Available,
                cacheWriteEvidence ? BillingEvidenceSource.VerifiedRawProviderResponse : BillingEvidenceSource.MicrosoftExtensionsAi)
            : new(null, BillingEvidenceStatus.Missing, BillingEvidenceSource.MicrosoftExtensionsAi);

    private static BillingMetadataEvidence MissingCachedInputEvidence(TokenUsageRecord usage) =>
        usage.MetadataEvidence! with
        {
            CachedInput = new(null, BillingEvidenceStatus.Missing, BillingEvidenceSource.MicrosoftExtensionsAi)
        };

}
