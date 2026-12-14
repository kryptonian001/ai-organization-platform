using Organization.Application.Interfaces.Financial;
using Organization.Application.Services.Financial;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;
using Organization.Infrastructure.Financial;
using Xunit;

namespace AgentEvaluationTests.Financial;

public sealed class ActualUsageCostCalculatorTests
{
    private static readonly DateTimeOffset EffectiveFrom =
        new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly DateTimeOffset CalculationTime =
        new(2026, 2, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly IModelPricingCatalog PricingCatalog = CreateCatalog();
    private static readonly IActualUsageCostCalculator Calculator =
        new ActualUsageCostCalculator(PricingCatalog);

    [Fact]
    public void COST_001_CompleteShortContextProducesCalculatedRecord()
    {
        var result = Calculator.Calculate(CreateUsage(10_000, 1_000, 4_000, 2_000, 500), CalculationTime);

        Assert.Equal(UsageCostStatus.Calculated, result.Status);
        Assert.Equal(0.0004m, result.InputCost);
        Assert.Equal(0.00004m, result.CachedInputCost);
        Assert.Equal(0.001m, result.CacheWriteCost);
        Assert.Equal(0.000125m, result.OutputCost);
        Assert.Equal(0.001565m, result.TotalCost);
    }

    [Fact]
    public void COST_002_MissingCacheWriteEvidenceKeepsAmountUnknown()
    {
        var usage = CreateUsage(10_000, 1_000, 4_000, null, null) with
        {
            MetadataEvidence = CreateEvidence(10_000, 1_000, 11_000, 4_000, null, 0,
                cacheWriteStatus: BillingEvidenceStatus.Missing)
        };

        var result = Calculator.Calculate(usage, CalculationTime);

        Assert.Equal(UsageCostStatus.Unknown, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Theory]
    [InlineData("input")]
    [InlineData("output")]
    [InlineData("cached")]
    public void COST_012_Through_COST_014_MissingRequiredInputCategoriesRemainUnknown(string category)
    {
        var usage = CreateUsage(100, 10, 0, 0, 0);
        var evidence = usage.MetadataEvidence!;
        usage = category switch
        {
            "input" => usage with
            {
                InputTokens = null,
                MetadataEvidence = evidence with
                {
                    Input = new(null, BillingEvidenceStatus.Missing, BillingEvidenceSource.MicrosoftExtensionsAi)
                }
            },
            "output" => usage with
            {
                OutputTokens = null,
                MetadataEvidence = evidence with
                {
                    Output = new(null, BillingEvidenceStatus.Missing, BillingEvidenceSource.MicrosoftExtensionsAi)
                }
            },
            _ => usage with
            {
                CachedInputTokens = null,
                MetadataEvidence = evidence with
                {
                    CachedInput = new(null, BillingEvidenceStatus.Missing, BillingEvidenceSource.MicrosoftExtensionsAi)
                }
            }
        };

        var result = Calculator.Calculate(usage, CalculationTime);

        Assert.Equal(UsageCostStatus.Unknown, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Fact]
    public void COST_003_ExplicitZeroIsNotUnknownAndZeroRequestIsDistinct()
    {
        var knownZero = Calculator.Calculate(CreateUsage(0, 0, 0, 0, 0), CalculationTime);
        var unknown = Calculator.Calculate(CreateUsage(0, 0, 0, null, 0), CalculationTime);
        var oneZeroCategory = Calculator.Calculate(CreateUsage(100, 10, 0, 0, 0), CalculationTime);

        Assert.Equal(UsageCostStatus.KnownZero, knownZero.Status);
        Assert.Equal(0m, knownZero.TotalCost);
        Assert.Equal(UsageCostStatus.Unknown, unknown.Status);
        Assert.Null(unknown.TotalCost);
        Assert.Equal(UsageCostStatus.Calculated, oneZeroCategory.Status);
        Assert.True(oneZeroCategory.TotalCost > 0m);
    }

    [Fact]
    public void COST_004_EstimatedAndCalculatedStatusesRemainDistinct()
    {
        var actual = Calculator.Calculate(CreateUsage(1, 1, 0, 0, 0), CalculationTime);

        Assert.Equal(UsageCostStatus.Calculated, actual.Status);
        Assert.NotEqual(UsageCostStatus.Estimated, actual.Status);
    }

    [Fact]
    public void COST_005_RequestedAndReportedModelsRemainDistinctWithoutFallback()
    {
        var usage = CreateUsage(1_000, 500, 200, 0, 0) with
        {
            ActualModel = null
        };

        var result = Calculator.Calculate(usage, CalculationTime);

        Assert.Equal(UsageCostStatus.IncompleteUsage, result.Status);
        Assert.Null(result.Model);
        Assert.Equal(usage.RequestedModel, result.RequestedModel);
    }

    [Fact]
    public void COST_006_ProviderAndInternalRequestIdentitiesArePreserved()
    {
        var usage = CreateUsage(1_000, 500, 200, 0, 0);
        var result = Calculator.Calculate(usage, CalculationTime);

        Assert.Equal(usage.RequestId, result.RequestId);
        Assert.Equal(usage.ProviderRequestId, result.ProviderRequestId);
        Assert.Equal(usage.ProviderCompletionId, result.ProviderCompletionId);
    }

    [Fact]
    public void COST_007_ExecutionAndAssignmentCorrelationArePreserved()
    {
        var usage = CreateUsage(1_000, 500, 200, 0, 0);
        var result = Calculator.Calculate(usage, CalculationTime);

        Assert.Equal(usage.ExecutionId, result.ExecutionId);
        Assert.Equal(usage.AssignmentId, result.AssignmentId);
        Assert.Equal(usage.EmployeeIdentity, result.EmployeeIdentity);
    }

    [Fact]
    public void COST_008_RetentionEvidenceIsDefensivelyCopied()
    {
        var usage = CreateUsage(1_000, 500, 200, 0, 0);
        var evidence = new Dictionary<string, BillingTokenEvidence>
        {
            [nameof(CacheWriteRetention.ThirtyMinutes)] = new(0, BillingEvidenceStatus.Available,
                BillingEvidenceSource.VerifiedRawProviderResponse)
        };
        var cost = Calculator.Calculate(usage with { CacheWriteRetentionTokens = evidence }, CalculationTime);
        evidence.Clear();

        Assert.Single(cost.CacheWriteRetentionTokens);
        Assert.Throws<NotSupportedException>(() =>
            ((IDictionary<string, BillingTokenEvidence>)cost.CacheWriteRetentionTokens).Clear());
    }

    [Fact]
    public void COST_009_SelectedImmutablePricingSnapshotIdentityIsRetained()
    {
        var usage = CreateUsage(1_000, 500, 200, 0, 0);
        var result = Calculator.Calculate(usage, CalculationTime);

        var resolved = PricingCatalog.FindSnapshot(result.PricingId!.Value);

        Assert.Equal(PricingResolutionStatus.Found, resolved.Status);
        Assert.Equal(result.PricingId, resolved.Snapshot!.PricingId);
    }

    [Fact]
    public void COST_010_CurrencyIsPreserved()
    {
        var result = Calculator.Calculate(CreateUsage(1_000, 500, 200, 0, 0), CalculationTime);

        Assert.Equal("USD", result.Currency);
    }

    [Theory]
    [InlineData(-1L, 10L, 10L, 0L, 0L)]
    [InlineData(10L, -1L, 9L, 0L, 0L)]
    [InlineData(10L, 1L, 11L, -1L, 0L)]
    [InlineData(10L, 1L, 11L, 0L, -1L)]
    public void COST_020_Through_COST_023_NegativeCountsAreRejected(
        long input, long output, long total, long cached, long cacheWrite)
    {
        var usage = CreateUsage(input, output, cached, cacheWrite, 0) with
        {
            TotalTokens = total,
            MetadataEvidence = CreateEvidence(input, output, total, cached, cacheWrite, 0,
                invalidNegativeValues: true)
        };

        Assert.Equal(UsageCostStatus.InvalidUsage, Calculator.Calculate(usage, CalculationTime).Status);
    }

    [Fact]
    public void COST_024_Through_COST_028_InvalidSubsetAndReasoningRelationshipsAreRejected()
    {
        var cachedExceedsInput = CreateUsage(10, 1, 11, 0, 0);
        var cacheWriteExceedsInput = CreateUsage(10, 1, 1, 11, 0);
        var combinedExceedsInput = CreateUsage(10, 1, 11, 6, 5);
        var reasoningExceedsOutput = CreateUsage(10, 1, 11, 0, 0) with
        {
            ReasoningTokens = 2,
            MetadataEvidence = CreateEvidence(10, 1, 11, 0, 0, 2)
        };
        var negativeReasoning = CreateUsage(10, 1, 0, 0, -1) with
        {
            MetadataEvidence = CreateEvidence(10, 1, 11, 0, 0, -1, invalidNegativeValues: true)
        };

        Assert.Equal(UsageCostStatus.InvalidUsage, Calculator.Calculate(cachedExceedsInput, CalculationTime).Status);
        Assert.Equal(UsageCostStatus.InvalidUsage, Calculator.Calculate(cacheWriteExceedsInput, CalculationTime).Status);
        Assert.Equal(UsageCostStatus.InvalidUsage, Calculator.Calculate(combinedExceedsInput, CalculationTime).Status);
        Assert.Equal(UsageCostStatus.InvalidUsage, Calculator.Calculate(reasoningExceedsOutput, CalculationTime).Status);
        Assert.Equal(UsageCostStatus.InvalidUsage, Calculator.Calculate(negativeReasoning, CalculationTime).Status);
    }

    [Fact]
    public void COST_029_InconsistentTotalIsRejected()
    {
        var usage = CreateUsage(10, 1, 9, 0, 0) with
        {
            TotalTokens = 12,
            MetadataEvidence = CreateEvidence(10, 1, 12, 0, 0, 0)
        };

        Assert.Equal(UsageCostStatus.InvalidUsage, Calculator.Calculate(usage, CalculationTime).Status);
    }

    [Fact]
    public void COST_030_TokenAdditionOverflowIsRejected()
    {
        var usage = CreateUsage(long.MaxValue, 1, 0, 0, 0) with
        {
            TotalTokens = long.MaxValue,
            MetadataEvidence = CreateEvidence(long.MaxValue, 1, long.MaxValue, 0, 0, 0)
        };

        Assert.Equal(UsageCostStatus.InvalidUsage, Calculator.Calculate(usage, CalculationTime).Status);
    }

    [Fact]
    public void COST_031_CompletedStreamWithoutTerminalBillingEvidenceRemainsUnknown()
    {
        var usage = CreateUsage(1_000, 500, 200, 0, 0) with
        {
            IsStreaming = true,
            MetadataEvidence = CreateEvidence(1_000, 500, 1_500, 200, 0, 0,
                streamCompleted: true)
        };

        var result = Calculator.Calculate(usage, CalculationTime);

        Assert.Equal(UsageCostStatus.Unknown, result.Status);
        Assert.Equal(BillingEvidenceStatus.Unavailable, result.BillingEvidence!.StreamingTerminalStatus);
    }

    [Fact]
    public void COST_031_AmbiguousStreamingUsageRemainsUnknown()
    {
        var usage = CreateUsage(1_000, 500, 200, 0, 0) with
        {
            IsStreaming = true,
            MetadataEvidence = CreateEvidence(1_000, 500, 1_500, 200, 0, 0, streamCompleted: true) with
            {
                MetadataStatus = BillingEvidenceStatus.Ambiguous
            }
        };

        var result = Calculator.Calculate(usage, CalculationTime);

        Assert.Equal(UsageCostStatus.Unknown, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Fact]
    public void COST_032_UnsupportedCacheWriteEvidenceIsNotZero()
    {
        var usage = CreateUsage(10_000, 1_000, 4_000, null, null) with
        {
            MetadataEvidence = CreateEvidence(10_000, 1_000, 11_000, 4_000, null, 0,
                cacheWriteStatus: BillingEvidenceStatus.Unsupported)
        };

        var result = Calculator.Calculate(usage, CalculationTime);

        Assert.Equal(UsageCostStatus.UnsupportedBillingEvidence, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Fact]
    public void COST_033_InvalidStatusRejectsCountsEvenWhenValuesArePresent()
    {
        var usage = CreateUsage(1_000, 500, 200, 0, 0) with
        {
            MetadataEvidence = CreateEvidence(1_000, 500, 1_500, 200, 0, 0,
                inputStatus: BillingEvidenceStatus.Invalid)
        };

        Assert.Equal(UsageCostStatus.InvalidUsage, Calculator.Calculate(usage, CalculationTime).Status);
    }

    [Fact]
    public void COST_034_SuccessfulStreamEnumerationDoesNotCompleteBillingEvidence()
    {
        var usage = CreateUsage(1_000, 500, 200, 0, 0) with
        {
            IsStreaming = true,
            MetadataEvidence = CreateEvidence(1_000, 500, 1_500, 200, 0, 0,
                streamCompleted: true)
        };

        Assert.Equal(UsageCostStatus.Unknown, Calculator.Calculate(usage, CalculationTime).Status);
    }

    [Theory]
    [InlineData(UsageExecutionStatus.Failed)]
    [InlineData(UsageExecutionStatus.Cancelled)]
    [InlineData(UsageExecutionStatus.Incomplete)]
    public void COST_035_Through_COST_037_FailedAndInterruptedRequestsRetainUnknownExposure(
        UsageExecutionStatus status)
    {
        var usage = CreateUsage(null, null, null, null, null) with
        {
            Status = status,
            MetadataEvidence = BillingMetadataEvidence.Unknown(BillingEvidenceSource.MicrosoftExtensionsAi)
        };

        var result = Calculator.Calculate(usage, CalculationTime);

        Assert.Equal(UsageCostStatus.Unknown, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Fact]
    public void COST_038_MissingProviderRequestIdDoesNotEstablishZero()
    {
        var result = Calculator.Calculate(CreateUsage(1_000, 500, 200, null, null) with
        {
            ProviderRequestId = null,
            MetadataEvidence = BillingMetadataEvidence.Unknown(BillingEvidenceSource.MicrosoftExtensionsAi)
        }, CalculationTime);

        Assert.Equal(UsageCostStatus.Unknown, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Fact]
    public void COST_039_SyntheticCacheWriteEvidenceOnlySupportsFormulaTests()
    {
        var result = Calculator.Calculate(CreateUsage(10_000, 1_000, 4_000, 2_000, 500), CalculationTime);

        Assert.Equal(0.001565m, result.TotalCost);
        Assert.Equal(BillingEvidenceSource.VerifiedRawProviderResponse, result.BillingEvidence!.CacheWrite!.Source);
    }

    [Fact]
    public void COST_040_ValidIndependentCountsAreNotRewritten()
    {
        var usage = CreateUsage(10_000, 1_000, 4_000, 2_000, 500);

        Calculator.Calculate(usage, CalculationTime);

        Assert.Equal(10_000, usage.InputTokens);
        Assert.Equal(4_000, usage.CachedInputTokens);
        Assert.Equal(2_000, usage.CacheWriteTokens);
    }

    [Fact]
    public void COST_041_Through_COST_045_ContextBandsAndMaximumAreResolvedByInputCount()
    {
        var catalog = CreateCatalog();
        var calculator = new ActualUsageCostCalculator(catalog);
        var shortResult = calculator.Calculate(CreateUsage(272_000, 0, 0, 0, 0), CalculationTime);
        var longResult = calculator.Calculate(CreateUsage(272_001, 0, 0, 0, 0), CalculationTime);
        var maximumResult = calculator.Calculate(CreateUsage(922_000, 0, 0, 0, 0), CalculationTime);
        var overMaximum = calculator.Calculate(CreateUsage(922_001, 0, 0, 0, 0), CalculationTime);

        Assert.NotEqual(shortResult.PricingId, longResult.PricingId);
        Assert.Equal(longResult.PricingId, maximumResult.PricingId);
        Assert.Equal(UsageCostStatus.MissingPricing, overMaximum.Status);
        Assert.Null(overMaximum.TotalCost);
    }

    [Fact]
    public void COST_047_AmbiguousPricingResolutionCannotProduceAnAmount()
    {
        var catalog = new Moq.Mock<IModelPricingCatalog>(Moq.MockBehavior.Strict);
        catalog.Setup(value => value.Resolve(Moq.It.IsAny<ModelPricingQuery>()))
            .Returns(new ModelPricingResolution(PricingResolutionStatus.Ambiguous));
        var calculator = new ActualUsageCostCalculator(catalog.Object);

        var result = calculator.Calculate(CreateUsage(1_000, 500, 200, 0, 0), CalculationTime);

        Assert.Equal(UsageCostStatus.AmbiguousPricing, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Fact]
    public void COST_048_Through_COST_049_UnauthorizedTierAndRegionAreRejected()
    {
        var source = CreateSnapshots()[0];
        var fastSnapshot = ReDimension(source, ProcessingTiers.Fast, "Global", PricingRegionEligibility.Supported);
        var regionSnapshot = ReDimension(source, ProcessingTiers.Standard, "Private", PricingRegionEligibility.Unsupported);
        var fastCalculator = new ActualUsageCostCalculator(new InMemoryModelPricingCatalog([], [fastSnapshot]));
        var regionCalculator = new ActualUsageCostCalculator(new InMemoryModelPricingCatalog([], [regionSnapshot]));

        var fastResult = fastCalculator.Calculate(CreateUsage(1_000, 500, 200, 0, 0) with
        {
            ActualProcessingTier = ProcessingTiers.Fast
        }, CalculationTime);
        var regionResult = regionCalculator.Calculate(CreateUsage(1_000, 500, 200, 0, 0) with
        {
            PricingRegion = "Private"
        }, CalculationTime);

        Assert.Equal(UsageCostStatus.UnauthorizedPricing, fastResult.Status);
        Assert.Equal(UsageCostStatus.UnauthorizedPricing, regionResult.Status);
        Assert.Null(fastResult.TotalCost);
        Assert.Null(regionResult.TotalCost);
    }

    [Fact]
    public void COST_046_Through_COST_050_MissingOrUnauthorizedPricingCannotProduceAmount()
    {
        var noMatch = new ActualUsageCostCalculator(new InMemoryModelPricingCatalog([], []));
        var missing = noMatch.Calculate(CreateUsage(1_000, 500, 200, 0, 0), CalculationTime);
        var unsupportedRegion = Calculator.Calculate(CreateUsage(1_000, 500, 200, 0, 0) with
        {
            PricingRegion = "UnknownRegion"
        }, CalculationTime);
        var unsupportedCurrency = Calculator.Calculate(CreateUsage(1_000, 500, 200, 0, 0) with
        {
            Currency = "EUR"
        }, CalculationTime);

        Assert.Equal(UsageCostStatus.MissingPricing, missing.Status);
        Assert.Equal(UsageCostStatus.MissingPricing, unsupportedRegion.Status);
        Assert.Equal(UsageCostStatus.MissingPricing, unsupportedCurrency.Status);
        Assert.Null(missing.TotalCost);
    }

    [Fact]
    public void COST_051_MissingReportedTierDoesNotFallBackToRequestedTier()
    {
        var result = Calculator.Calculate(CreateUsage(1_000, 500, 200, 0, 0) with
        {
            ActualProcessingTier = null
        }, CalculationTime);

        Assert.Equal(UsageCostStatus.IncompleteUsage, result.Status);
        Assert.Null(result.PricingId);
        Assert.Null(result.TotalCost);
    }

    [Fact]
    public void COST_052_Through_COST_054_HistoricalTimeAndSnapshotAttributionAreStable()
    {
        var snapshots = CreateSnapshots();
        var boundary = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var historicalSnapshots = snapshots.Select(snapshot => CloneAt(snapshot,
            snapshot.EffectiveFrom, boundary, snapshot.InputPricePerMillionTokens!.Value)).ToArray();
        var updatedSnapshots = historicalSnapshots.Select(snapshot => CloneAt(snapshot,
            boundary, null, snapshot.InputPricePerMillionTokens!.Value * 2m)).ToArray();
        var calculator = new ActualUsageCostCalculator(new InMemoryModelPricingCatalog([], historicalSnapshots.Concat(updatedSnapshots)));
        var oldUsage = CreateUsage(1_000, 500, 200, 0, 0) with
        {
            StartedAt = new DateTimeOffset(2026, 12, 31, 23, 59, 59, TimeSpan.Zero)
        };
        var newUsage = oldUsage with { StartedAt = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero) };

        var oldResult = calculator.Calculate(oldUsage, CalculationTime);
        var newResult = calculator.Calculate(newUsage, CalculationTime);

        Assert.NotEqual(oldResult.PricingId, newResult.PricingId);
    }

    [Fact]
    public void COST_055_ThirtyMinuteRetentionIsSupportedOnlyWithExplicitEvidence()
    {
        var result = Calculator.Calculate(CreateUsage(10_000, 1_000, 4_000, 2_000, 500), CalculationTime);

        Assert.Equal(UsageCostStatus.Calculated, result.Status);
        Assert.Equal(0.001m, result.CacheWriteCost);
    }

    [Fact]
    public void COST_056_TwelveHourRetentionIsUnauthorized()
    {
        var usage = CreateUsage(10_000, 1_000, 4_000, 2_000, 500) with
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
            {
                [nameof(CacheWriteRetention.TwelveHours)] = new(2_000, BillingEvidenceStatus.Available,
                    BillingEvidenceSource.VerifiedRawProviderResponse)
            }
        };

        var result = Calculator.Calculate(usage, CalculationTime);

        Assert.Equal(UsageCostStatus.UnauthorizedPricing, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Theory]
    [InlineData(0L, 0L)]
    [InlineData(1L, 1L)]
    [InlineData(null, null)]
    public void NegativeRetentionEvidenceIsInvalidRegardlessOfCacheWriteAvailability(
        long? cacheWrite, long? recordedCacheWrite)
    {
        var usage = CreateUsage(100, 10, 0, recordedCacheWrite, 0) with
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
            {
                [nameof(CacheWriteRetention.ThirtyMinutes)] = new(
                    -1, BillingEvidenceStatus.Available, BillingEvidenceSource.VerifiedRawProviderResponse)
            }
        };
        if (cacheWrite is null)
        {
            usage = usage with
            {
                MetadataEvidence = usage.MetadataEvidence! with
                {
                    CacheWrite = new(null, BillingEvidenceStatus.Missing, BillingEvidenceSource.VerifiedRawProviderResponse)
                }
            };
        }

        var result = Calculator.Calculate(usage, CalculationTime);

        Assert.Equal(UsageCostStatus.InvalidUsage, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Theory]
    [InlineData(-1L, BillingEvidenceStatus.Available)]
    [InlineData(0L, BillingEvidenceStatus.Invalid)]
    public void RetentionEvidenceConflictingWithZeroCacheWriteIsInvalid(
        long retentionTokens, BillingEvidenceStatus status)
    {
        var usage = CreateUsage(100, 10, 0, 0, 0) with
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
            {
                [nameof(CacheWriteRetention.ThirtyMinutes)] = new(
                    retentionTokens, status, BillingEvidenceSource.VerifiedRawProviderResponse)
            }
        };

        var result = Calculator.Calculate(usage, CalculationTime);

        Assert.Equal(UsageCostStatus.InvalidUsage, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Fact]
    public void ExplicitZeroRetentionEvidenceAndOptionalAbsenceRemainDistinct()
    {
        var explicitZero = CreateUsage(100, 10, 0, 0, 0) with
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
            {
                [nameof(CacheWriteRetention.ThirtyMinutes)] = new(
                    0, BillingEvidenceStatus.Available, BillingEvidenceSource.VerifiedRawProviderResponse)
            }
        };
        var absent = CreateUsage(100, 10, 0, 0, 0) with
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>()
        };

        var explicitResult = Calculator.Calculate(explicitZero, CalculationTime);
        var absentResult = Calculator.Calculate(absent, CalculationTime);

        Assert.Equal(UsageCostStatus.Calculated, explicitResult.Status);
        Assert.Equal(0L, explicitResult.CacheWriteRetentionTokens[nameof(CacheWriteRetention.ThirtyMinutes)].Value);
        Assert.Empty(absentResult.CacheWriteRetentionTokens);
        Assert.Equal(UsageCostStatus.Calculated, absentResult.Status);
    }

    [Fact]
    public void NullAvailableRetentionEvidenceIsNotConvertedToZero()
    {
        var usage = CreateUsage(100, 10, 0, 0, 0) with
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
            {
                [nameof(CacheWriteRetention.ThirtyMinutes)] = new(
                    null, BillingEvidenceStatus.Available, BillingEvidenceSource.VerifiedRawProviderResponse)
            }
        };

        var result = Calculator.Calculate(usage, CalculationTime);

        Assert.Equal(UsageCostStatus.InvalidUsage, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Fact]
    public void PositiveRetentionEvidenceConflictingWithZeroTotalIsInvalid()
    {
        var usage = CreateUsage(100, 10, 0, 0, 0) with
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
            {
                [nameof(CacheWriteRetention.ThirtyMinutes)] = new(
                    1, BillingEvidenceStatus.Available, BillingEvidenceSource.VerifiedRawProviderResponse)
            }
        };

        var result = Calculator.Calculate(usage, CalculationTime);

        Assert.Equal(UsageCostStatus.InvalidUsage, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Fact]
    public void RetentionCategoryCountMustMatchPositiveCacheWriteTotal()
    {
        var usage = CreateUsage(100, 10, 0, 2, 0) with
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
            {
                [nameof(CacheWriteRetention.ThirtyMinutes)] = new(
                    1, BillingEvidenceStatus.Available, BillingEvidenceSource.VerifiedRawProviderResponse)
            }
        };

        var result = Calculator.Calculate(usage, CalculationTime);

        Assert.Equal(UsageCostStatus.InvalidUsage, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Fact]
    public void SharedFinancialValidatorRejectsRetentionEvidenceTheCalculatorRejects()
    {
        var validCost = Calculator.Calculate(CreateUsage(100, 10, 0, 0, 0), CalculationTime);
        var invalidRetention = new Dictionary<string, BillingTokenEvidence>
        {
            [nameof(CacheWriteRetention.ThirtyMinutes)] = new(
                -1, BillingEvidenceStatus.Available, BillingEvidenceSource.VerifiedRawProviderResponse)
        };
        var changedCost = validCost with { CacheWriteRetentionTokens = invalidRetention };
        var changedUsage = CreateUsage(100, 10, 0, 0, 0) with
        {
            CacheWriteRetentionTokens = invalidRetention
        };

        Assert.Equal(UsageCostStatus.InvalidUsage, Calculator.Calculate(changedUsage, CalculationTime).Status);
        Assert.False(FinancialUsageCostRecordValidator.TryValidate(changedCost, out _));
    }

    [Fact]
    public void PositiveCacheWriteRequiresVerifiedRawRetentionEvidence()
    {
        var usage = CreateUsage(100, 10, 0, 1, 0) with
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
            {
                [nameof(CacheWriteRetention.ThirtyMinutes)] = new(
                    1, BillingEvidenceStatus.Available, BillingEvidenceSource.MicrosoftExtensionsAi)
            }
        };

        var result = Calculator.Calculate(usage, CalculationTime);

        Assert.Equal(UsageCostStatus.InvalidUsage, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("thirtyMinutes")]
    [InlineData(" ThirtyMinutes")]
    public void NoncanonicalRetentionIdentifierIsRejected(string retentionIdentifier)
    {
        var usage = CreateUsage(100, 10, 0, 0, 0) with
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>
            {
                [retentionIdentifier] = new(0, BillingEvidenceStatus.Available,
                    BillingEvidenceSource.VerifiedRawProviderResponse)
            }
        };

        var result = Calculator.Calculate(usage, CalculationTime);

        Assert.Equal(UsageCostStatus.UnsupportedBillingEvidence, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Fact]
    public void ReasoningEvidenceMayBeAbsentWhenNoReasoningCountWasRecorded()
    {
        var usage = CreateUsage(100, 10, 0, 0, null) with
        {
            MetadataEvidence = CreateEvidence(100, 10, 110, 0, 0, null) with { Reasoning = null }
        };

        Assert.Equal(UsageCostStatus.Calculated, Calculator.Calculate(usage, CalculationTime).Status);
    }

    [Fact]
    public void RecordedReasoningCountWithoutEvidenceIsInvalid()
    {
        var usage = CreateUsage(100, 10, 0, 0, 3) with
        {
            MetadataEvidence = CreateEvidence(100, 10, 110, 0, 0, null) with { Reasoning = null }
        };

        Assert.Equal(UsageCostStatus.InvalidUsage, Calculator.Calculate(usage, CalculationTime).Status);
    }

    [Fact]
    public void AvailableHeaderEvidenceCannotEstablishTokenUsage()
    {
        var usage = CreateUsage(100, 10, 0, 0, 0);
        usage = usage with
        {
            MetadataEvidence = usage.MetadataEvidence! with
            {
                Input = new(100, BillingEvidenceStatus.Available, BillingEvidenceSource.VerifiedResponseHeader)
            }
        };

        Assert.Equal(UsageCostStatus.InvalidUsage, Calculator.Calculate(usage, CalculationTime).Status);
    }

    [Fact]
    public void AvailableEvidenceWithoutNumericValueIsInvalid()
    {
        var usage = CreateUsage(100, 10, 0, 0, 0);
        usage = usage with
        {
            MetadataEvidence = usage.MetadataEvidence! with
            {
                Input = new(null, BillingEvidenceStatus.Available, BillingEvidenceSource.MicrosoftExtensionsAi)
            }
        };

        Assert.Equal(UsageCostStatus.InvalidUsage, Calculator.Calculate(usage, CalculationTime).Status);
    }

    [Fact]
    public void MissingEvidenceCannotContainARecordedCount()
    {
        var usage = CreateUsage(100, 10, 0, 0, 0);
        usage = usage with
        {
            MetadataEvidence = usage.MetadataEvidence! with
            {
                Input = new(100, BillingEvidenceStatus.Missing, BillingEvidenceSource.MicrosoftExtensionsAi)
            }
        };

        Assert.Equal(UsageCostStatus.InvalidUsage, Calculator.Calculate(usage, CalculationTime).Status);
    }

    [Fact]
    public void COST_057_MissingRetentionIsNotInferredFromPricing()
    {
        var usage = CreateUsage(10_000, 1_000, 4_000, 2_000, 500) with
        {
            CacheWriteRetentionTokens = new Dictionary<string, BillingTokenEvidence>()
        };

        Assert.Equal(UsageCostStatus.Unknown, Calculator.Calculate(usage, CalculationTime).Status);
    }

    [Fact]
    public void COST_059_Through_COST_078_CategoryFormulaPreservesPrecisionAndDoesNotDoubleCount()
    {
        var shortResult = Calculator.Calculate(CreateUsage(10_000, 1_000, 4_000, 2_000, 500), CalculationTime);
        var longResult = Calculator.Calculate(CreateUsage(300_000, 10_000, 100_000, 50_000, 0), CalculationTime);
        var oneCached = Calculator.Calculate(CreateUsage(1, 0, 1, 0, 0), CalculationTime);
        var preciseSnapshots = CreateSnapshots().Select(snapshot => CloneRates(snapshot, 0.000001m)).ToArray();
        var preciseCalculator = new ActualUsageCostCalculator(new InMemoryModelPricingCatalog([], preciseSnapshots));
        var onePreciseInput = preciseCalculator.Calculate(CreateUsage(1, 0, 0, 0, 0), CalculationTime);

        Assert.Equal(0.001565m, shortResult.TotalCost);
        Assert.Equal(0.072m, longResult.TotalCost);
        Assert.Equal(0.00000001m, oneCached.TotalCost);
        Assert.Equal(0.000000000001m, onePreciseInput.TotalCost);
    }

    [Fact]
    public void COST_074_DecimalOverflowHasExplicitInvalidStatus()
    {
        var source = CreateSnapshots()[1];
        var oversized = new ModelPricingSnapshot(
            Guid.NewGuid(), source.Provider, source.Model, source.ProcessingTier, source.Region, source.Currency,
            source.EffectiveFrom, null, null, 0, long.MaxValue, long.MaxValue,
            decimal.MaxValue, 0m, 1m,
            [new KeyValuePair<CacheWriteRetention, decimal?>(CacheWriteRetention.ThirtyMinutes, 1m)],
            source.BillingProfile, source.RegionEligibility, source.Authorization, source.SourceReference,
            source.VerifiedAt, source.ApprovedBy, source.ApprovedAt, source.ApprovalReference);
        var calculator = new ActualUsageCostCalculator(new InMemoryModelPricingCatalog([], [oversized]));
        var usage = CreateUsage(long.MaxValue, 0, 0, 0, 0);

        var result = calculator.Calculate(usage, CalculationTime);

        Assert.Equal(UsageCostStatus.ArithmeticOverflow, result.Status);
        Assert.Null(result.TotalCost);
    }

    [Fact]
    public void COST_076_MissingRequiredCategoryPreventsCompleteCost()
    {
        var usage = CreateUsage(10_000, 1_000, 4_000, 2_000, null) with
        {
            CacheWriteTokens = null,
            MetadataEvidence = CreateEvidence(10_000, 1_000, 11_000, 4_000, null, 0,
                cacheWriteStatus: BillingEvidenceStatus.Missing)
        };

        Assert.Null(Calculator.Calculate(usage, CalculationTime).TotalCost);
    }

    private static TokenUsageRecord CreateUsage(
        long? input,
        long? output,
        long? cached,
        long? cacheWrite,
        long? reasoning)
    {
        long? total = input.HasValue && output.HasValue ? input.Value + output.Value : null;
        var record = new TokenUsageRecord(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "CTO", "OpenAI",
            "requested-model", "gpt-6-luna", input, output, total, cached,
            EffectiveFrom.AddDays(1), EffectiveFrom.AddDays(1).AddSeconds(1), TimeSpan.FromSeconds(1),
            UsageExecutionStatus.Completed, null, false,
            ProcessingTiers.Standard, ProcessingTiers.Standard,
            "provider-request", "provider-completion", reasoning, cacheWrite,
            CreateEvidence(input, output, total, cached, cacheWrite, reasoning),
            "CTO", "Global", "USD", "organization-a")
        {
            CacheWriteRetentionTokens = cacheWrite is > 0
                ? new Dictionary<string, BillingTokenEvidence>
                {
                    [nameof(CacheWriteRetention.ThirtyMinutes)] = new(cacheWrite,
                        BillingEvidenceStatus.Available, BillingEvidenceSource.VerifiedRawProviderResponse)
                }
                : new Dictionary<string, BillingTokenEvidence>()
        };

        return record;
    }

    private static BillingMetadataEvidence CreateEvidence(
        long? input,
        long? output,
        long? total,
        long? cached,
        long? cacheWrite,
        long? reasoning,
        BillingEvidenceStatus inputStatus = BillingEvidenceStatus.Available,
        BillingEvidenceStatus cacheWriteStatus = BillingEvidenceStatus.Available,
        bool streamCompleted = false,
        bool invalidNegativeValues = false)
    {
        var source = BillingEvidenceSource.VerifiedRawProviderResponse;
        return new BillingMetadataEvidence(
            Evidence(input, invalidNegativeValues && input < 0 ? BillingEvidenceStatus.Invalid : inputStatus, source),
            Evidence(output, invalidNegativeValues && output < 0 ? BillingEvidenceStatus.Invalid : BillingEvidenceStatus.Available, source),
            Evidence(total, invalidNegativeValues && total < 0 ? BillingEvidenceStatus.Invalid : BillingEvidenceStatus.Available, source),
            Evidence(cached, invalidNegativeValues && cached < 0 ? BillingEvidenceStatus.Invalid : BillingEvidenceStatus.Available, source),
            Evidence(cacheWrite, invalidNegativeValues && cacheWrite < 0 ? BillingEvidenceStatus.Invalid : cacheWriteStatus, source),
            Evidence(reasoning, invalidNegativeValues && reasoning < 0 ? BillingEvidenceStatus.Invalid : BillingEvidenceStatus.Available, source),
            BillingEvidenceStatus.Available,
            BillingEvidenceStatus.Unavailable,
            streamCompleted,
            null,
            true,
            source);
    }

    private static BillingTokenEvidence Evidence(long? value, BillingEvidenceStatus status, BillingEvidenceSource source) =>
        new(value, value is null && status == BillingEvidenceStatus.Available ? BillingEvidenceStatus.Missing : status, source);

    private static IModelPricingCatalog CreateCatalog() =>
        new InMemoryModelPricingCatalog([], CreateSnapshots());

    private static ModelPricingSnapshot[] CreateSnapshots() =>
    [
        CreateSnapshot(0, 272_000, 922_000, 0.10m, 0.01m, 0.50m, 0.125m),
        CreateSnapshot(272_001, 922_000, 922_000, 0.20m, 0.02m, 0.75m, 0.25m)
    ];

    private static ModelPricingSnapshot CreateSnapshot(
        long minimum,
        long? maximum,
        long maximumSupported,
        decimal input,
        decimal cached,
        decimal cacheWrite,
        decimal output)
    {
        var cacheWrites = new[]
        {
            new KeyValuePair<CacheWriteRetention, decimal?>(CacheWriteRetention.ThirtyMinutes, cacheWrite)
        };
        return new ModelPricingSnapshot(
            Guid.NewGuid(), "OpenAI", "gpt-6-luna", ProcessingTiers.Standard, "Global", "USD",
            EffectiveFrom, null, null, minimum, maximum, maximumSupported,
            input, cached, output, cacheWrites, PricingBillingProfile.StandardTextTokens,
            PricingRegionEligibility.Supported, PricingAuthorization.ExecutionApproved,
            "https://example.invalid/synthetic", EffectiveFrom.AddDays(-2),
            "SyntheticEvaluator", EffectiveFrom.AddDays(-1), "SYNTHETIC-APPROVAL");
    }

    private static ModelPricingSnapshot ReDimension(
        ModelPricingSnapshot source,
        string processingTier,
        string region,
        PricingRegionEligibility regionEligibility) =>
        new(
            Guid.NewGuid(), source.Provider, source.Model, processingTier, region, source.Currency,
            source.EffectiveFrom, null, null, 0, 922_000, 922_000,
            source.InputPricePerMillionTokens, source.CachedInputPricePerMillionTokens,
            source.OutputPricePerMillionTokens, source.CacheWritePrices, source.BillingProfile,
            regionEligibility, PricingAuthorization.EstimationOnly, source.SourceReference,
            source.VerifiedAt, source.ApprovedBy, source.ApprovedAt, source.ApprovalReference);

    private static ModelPricingSnapshot CloneRates(
        ModelPricingSnapshot source,
        decimal inputRate) =>
        new(
            Guid.NewGuid(), source.Provider, source.Model, source.ProcessingTier, source.Region, source.Currency,
            source.EffectiveFrom, source.EffectiveUntil, null, source.MinimumInputTokens, source.MaximumInputTokens,
            source.MaximumSupportedInputTokens, inputRate, inputRate, inputRate,
            [new KeyValuePair<CacheWriteRetention, decimal?>(CacheWriteRetention.ThirtyMinutes, inputRate)],
            source.BillingProfile, source.RegionEligibility, source.Authorization, source.SourceReference,
            source.VerifiedAt, source.ApprovedBy, source.ApprovedAt, source.ApprovalReference);

    private static ModelPricingSnapshot CloneAt(
        ModelPricingSnapshot source,
        DateTimeOffset effectiveFrom,
        DateTimeOffset? effectiveUntil,
        decimal inputRate) =>
        new(
            Guid.NewGuid(), source.Provider, source.Model, source.ProcessingTier, source.Region, source.Currency,
            effectiveFrom, effectiveUntil, null, source.MinimumInputTokens, source.MaximumInputTokens,
            source.MaximumSupportedInputTokens, inputRate, source.CachedInputPricePerMillionTokens,
            source.OutputPricePerMillionTokens, source.CacheWritePrices, source.BillingProfile,
            source.RegionEligibility, source.Authorization, source.SourceReference, effectiveFrom.AddDays(-2),
            "SyntheticEvaluator", effectiveFrom.AddDays(-1), "SYNTHETIC-APPROVAL");
}
