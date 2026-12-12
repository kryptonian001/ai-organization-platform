# FIN-PRICING-002B pricing validation matrix

The dispositions below distinguish executable evidence from requirements that remain open. A passing test that does not assert the specified behavior is not used as evidence for that scenario.

| Scenario | Requirement | Disposition |
|---|---|---|
| FIN-CAT-001 | Approved snapshot | `CheckedInPricingSnapshotTests.ApprovedStandardScheduleResolvesAtExactBoundaries` |
| FIN-CAT-002 | Immutable identity | `ModelPricingSnapshotCatalogTests.CacheWriteRetentionIsDeepCopiedAndMissingNeverBecomesZero` checks all snapshot properties have no setter |
| FIN-CAT-003 | Deep collection immutability | `ModelPricingSnapshotCatalogTests.CacheWriteRetentionIsDeepCopiedAndMissingNeverBecomesZero` |
| FIN-CAT-004 | Reject negative rates | `ModelPricingSnapshotCatalogTests.RejectsInvalidIdentityIntervalsRatesAndCacheCategories` |
| FIN-CAT-005 | Missing versus zero | `ModelPricingSnapshotCatalogTests.MissingRequiredRateAndExplicitZeroHaveDistinctErrors` and `CacheWriteRetentionIsDeepCopiedAndMissingNeverBecomesZero` |
| FIN-CAT-006 | Decimal precision | `ModelPricingSnapshotCatalogTests.SerializationPreservesDecimalPrecisionAndDuplicateBandsAreRejected` |
| FIN-CAT-007 | Invalid currency | `ModelPricingSnapshotCatalogTests.RejectsInvalidIdentityIntervalsRatesAndCacheCategories` |
| FIN-CAT-008 | Required identity | `ModelPricingSnapshotCatalogTests.RejectsInvalidIdentityIntervalsRatesAndCacheCategories` |
| FIN-CAT-009 | Zero input | `CheckedInPricingSnapshotTests.ApprovedStandardScheduleResolvesAtExactBoundaries`, input 0 |
| FIN-CAT-010 | 271,999 input | Same method, input 271999 |
| FIN-CAT-011 | 272,000 input | Same method, input 272000 |
| FIN-CAT-012 | 272,001 input | Same method, input 272001 |
| FIN-CAT-013 | Negative input | `CheckedInPricingSnapshotTests.MissingUnknownAndUnauthorizedDimensionsDoNotFallBack` |
| FIN-CAT-014 | Unknown input | `CheckedInPricingSnapshotTests.MissingUnknownAndUnauthorizedDimensionsDoNotFallBack` |
| FIN-CAT-015 | Overlapping context | `ModelPricingSnapshotCatalogTests.ValidatesEveryTimeSliceRatherThanRequiringIdenticalBandVersions` |
| FIN-CAT-016 | Context gap | `ModelPricingSnapshotCatalogTests.ValidatesEveryTimeSliceRatherThanRequiringIdenticalBandVersions` |
| FIN-CAT-017 | Invalid context interval | `ModelPricingSnapshotCatalogTests.RejectsInvalidIdentityIntervalsRatesAndCacheCategories` |
| FIN-CAT-018 | Duplicate context band | `ModelPricingSnapshotCatalogTests.SerializationPreservesDecimalPrecisionAndDuplicateBandsAreRejected` |
| FIN-CAT-019 | Safe boundary arithmetic | `ModelPricingSnapshotCatalogTests.LongMaxBoundaryIsSafe` |
| FIN-CAT-020 | Exact provider | `ModelPricingSnapshotCatalogTests.ExactDimensionsAndTimeAreEnforced` |
| FIN-CAT-021 | Exact model | `ModelPricingSnapshotCatalogTests.ExactDimensionsAndTimeAreEnforced` |
| FIN-CAT-022 | Exact tier | `CheckedInPricingSnapshotTests.MissingUnknownAndUnauthorizedDimensionsDoNotFallBack` |
| FIN-CAT-023 | Exact region | `ModelPricingSnapshotCatalogTests.ExactDimensionsAndTimeAreEnforced` |
| FIN-CAT-024 | Exact currency | `ModelPricingSnapshotCatalogTests.ExactDimensionsAndTimeAreEnforced` |
| FIN-CAT-025 | Unknown model | `ModelPricingSnapshotCatalogTests.ExactDimensionsAndTimeAreEnforced` |
| FIN-CAT-026 | Unknown tier | `ModelPricingSnapshotCatalogTests.UnknownAndInvalidQueriesFailClosed` |
| FIN-CAT-027 | Duplicate ID | `ModelPricingSnapshotCatalogTests.SerializationPreservesDecimalPrecisionAndDuplicateBandsAreRejected` |
| FIN-CAT-028 | Conflicting ID | `ModelPricingSnapshotCatalogTests.RejectsDuplicateIdsAndPreservesLegacyCompatibilityAndLookup` |
| FIN-CAT-029 | Effective-from inclusive | `CheckedInPricingSnapshotTests.ApprovedStandardScheduleResolvesAtExactBoundaries` queries exactly at effective-from |
| FIN-CAT-030 | Effective-until exclusive | `ModelPricingSnapshotCatalogTests.ExactDimensionsAndTimeAreEnforced` |
| FIN-CAT-031 | Historical lookup | `ModelPricingSnapshotCatalogTests.ValidatesEveryTimeSliceRatherThanRequiringIdenticalBandVersions` |
| FIN-CAT-032 | Future price | `ModelPricingSnapshotCatalogTests.ExactDimensionsAndTimeAreEnforced` |
| FIN-CAT-033 | Expired price | `ModelPricingSnapshotCatalogTests.ExactDimensionsAndTimeAreEnforced` |
| FIN-CAT-034 | Overlapping effective intervals | `ModelPricingSnapshotCatalogTests.ValidatesEveryTimeSliceRatherThanRequiringIdenticalBandVersions` |
| FIN-CAT-035 | Earlier snapshot unchanged | `ModelPricingSnapshotCatalogTests.HistoricalSnapshotRemainsUnchangedAfterNewVersionIsAdded` |
| FIN-CAT-036 | Missing historical price | `CheckedInPricingSnapshotTests.MissingUnknownAndUnauthorizedDimensionsDoNotFallBack` |
| FIN-CAT-037 | Unknown provider-effective date | `ModelPricingSnapshotCatalogTests.ProviderDateOptionalAndVerificationMayFollowApproval` |
| FIN-CAT-038 | 30-minute cache-write rate | `CheckedInPricingSnapshotTests.ApprovedStandardScheduleResolvesAtExactBoundaries` |
| FIN-CAT-039 | Unknown retention | `ModelPricingSnapshotCatalogTests.CacheWriteRetentionIsDeepCopiedAndMissingNeverBecomesZero` |
| FIN-CAT-040 | 12-hour execution unauthorized | `ModelPricingSnapshotCatalogTests.CacheWriteRetentionIsDeepCopiedAndMissingNeverBecomesZero` checks unsupported status; `RejectsInvalidIdentityIntervalsRatesAndCacheCategories` rejects configured 12-hour rates |
| FIN-CAT-041 | Fast estimation-only | `CheckedInPricingSnapshotTests.MissingUnknownAndUnauthorizedDimensionsDoNotFallBack` |
| FIN-CAT-042 | Flex/Batch unauthorized | `CheckedInPricingSnapshotTests.MissingUnknownAndUnauthorizedDimensionsDoNotFallBack` |
| FIN-CAT-043 | Regional isolation | `CheckedInPricingSnapshotTests.MissingUnknownAndUnauthorizedDimensionsDoNotFallBack` |
| FIN-CAT-044 | Approval evidence | `ModelPricingSnapshotCatalogTests.AuthorizationAndRegionFailClosed` |
| FIN-CAT-045 | Unapproved execution | `ModelPricingSnapshotCatalogTests.AuthorizationAndRegionFailClosed` |
| FIN-CAT-046 | Checked-in configuration | `CheckedInPricingSnapshotTests.ApprovedStandardScheduleResolvesAtExactBoundaries` |
| FIN-CAT-047 | Invalid startup configuration | `CheckedInPricingSnapshotTests.InvalidSnapshotConfigurationRejectsApplicationStartup`, `RequiredButMissingSnapshotsRejectApplicationStartup`, `IncompleteExecutionEligibilityRejectsApplicationStartup`, and `MissingRequiredCacheWriteRateRejectsApplicationStartup` |
| FIN-CAT-048 | Actual application catalog | `CheckedInPricingSnapshotTests.ActualApplicationUsesConfiguredCatalogWithoutProviderRequests` |
| FIN-CAT-049 | Approved Standard schedule | `CheckedInPricingSnapshotTests.ApprovedStandardScheduleResolvesAtExactBoundaries`, all five cases |
| FIN-CAT-050 | Concurrent reads | `CheckedInPricingSnapshotTests.ConcurrentReadsReturnTheSameSnapshot` |
| FIN-CAT-051 | Provider authorization | `AgentEvaluationTests.Security.ProviderRequestPolicyTests.POLICY_003_UnauthorizedProvidersAreRejected`, `POLICY_004_UnauthorizedModelsAreRejected`, and `POLICY_005_UnauthorizedTiersAreRejected` |
| FIN-CAT-052 | Estimation activation interlock | `AgentEvaluationTests.Security.InputBoundApplicationAcceptanceTests.ProductionAllowEstimatesStartupIsRejected` |
| FIN-CAT-053 | Financial consumer compatibility | `AgentEvaluationTests.Financial.ProcessingTierFinancialTests.FIN_TIER_007_UnsupportedContextIsUnknown`, `FIN_TIER_009_LunaStandardArithmetic`, and `UsageCostCalculatorTests.FIN_CALC_001_CalculatesExactCost` plus full named regression comparison |
| FPC-SRC-008 | Reject independently valid but unapproved rates | `CheckedInPricingSnapshotTests.ValidButUnapprovedRateRejectsActualApplicationStartup` exercises each band and billing rate, including zero cache rates and absent flag |
| FPC-SRC-008 | Require approved bands and model maximum | `CheckedInPricingSnapshotTests.ContiguousButUnapprovedBoundariesRejectActualApplicationStartup` and `ValidShortOnlyScheduleRejectsActualApplicationStartup` construct valid generic catalogs before checking startup rejection |

Unqualified test classes in this table are in the `AgentEvaluationTests.Financial` namespace. Catalog-level historical resolution does not retrofit historical context or cache-write metadata into legacy financial consumers; that compatibility limitation is documented separately.
