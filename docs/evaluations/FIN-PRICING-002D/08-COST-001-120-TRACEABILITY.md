# FIN-PRICING-002D - COST-001 through COST-120 Traceability

`PASS` means evidence was exercised or directly inspected for the stated behavior. `PARTIAL` identifies an unverified slice and is not a pass. `DEFERRED` means the capability is deliberately unsupported and remains visibly unknown. Test abbreviations: `AUC` = `ActualUsageCostCalculatorTests`; `AGG` = `UsageCostAggregationTests`; `APP` = `ActualFinancialApplicationTests`; `CONC` = `BillingMetadataConcurrencyTests`; `MAF` = `BillingMetadataApplicationAcceptanceTests`; `SEC` = existing application/security tests.

| ID | Disposition | Evidence |
|---|---|---|
| COST-001 | PASS | AUC `COST_001_CompleteShortContextProducesCalculatedRecord`; full category values asserted. |
| COST-002 | PASS | AUC `COST_002_MissingCacheWriteEvidenceKeepsAmountUnknown`; amount remains null. |
| COST-003 | PASS | AUC `COST_003_ExplicitZeroIsNotUnknownAndZeroRequestIsDistinct`; zero request, unknown request and a zero category are distinct. |
| COST-004 | PASS | AUC `COST_004_EstimatedAndCalculatedStatusesRemainDistinct`; aggregate estimate separation also in AGG `COST_099`. |
| COST-005 | PASS | AUC `COST_005_RequestedAndReportedModelsRemainDistinctWithoutFallback`; missing reported model does not use requested model. |
| COST-006 | PASS | AUC `COST_006_ProviderAndInternalRequestIdentitiesArePreserved`. |
| COST-007 | PASS | AUC `COST_007_ExecutionAndAssignmentCorrelationArePreserved`. |
| COST-008 | PASS | AUC `COST_008_RetentionEvidenceIsDefensivelyCopied`. |
| COST-009 | PASS | AUC `COST_009_SelectedImmutablePricingSnapshotIdentityIsRetained`. |
| COST-010 | PASS | AUC `COST_010_CurrencyIsPreserved`; AGG `COST_091` keeps currencies separate. |
| COST-011 | PASS | AUC `COST_001`; complete valid synthetic evidence is accepted. |
| COST-012 | PASS | AUC `COST_012_Through_COST_014_MissingRequiredInputCategoriesRemainUnknown`, input case. |
| COST-013 | PASS | Same AUC theory, output case. |
| COST-014 | PASS | Same AUC theory, cached-input case. |
| COST-015 | PASS | AUC `COST_002`; missing cache-write evidence is unknown, not zero. |
| COST-016 | PASS | AUC `COST_057_MissingRetentionIsNotInferredFromPricing`. |
| COST-017 | PASS | AUC `COST_005`; missing reported model yields incomplete usage with null cost. |
| COST-018 | PASS | AUC `COST_051_MissingReportedTierDoesNotFallBackToRequestedTier`. |
| COST-019 | PASS | AUC `COST_003`; explicit zero for observed categories is preserved. |
| COST-020 | PASS | AUC `COST_020_Through_COST_023_NegativeCountsAreRejected`, negative input case. |
| COST-021 | PASS | Same AUC theory, negative output case. |
| COST-022 | PASS | Same AUC theory, negative cached-input case. |
| COST-023 | PASS | Same AUC theory, negative cache-write case. |
| COST-024 | PASS | AUC `COST_024_Through_COST_028_InvalidSubsetAndReasoningRelationshipsAreRejected`; negative reasoning included. |
| COST-025 | PASS | Same AUC relationship test; cached input exceeding input is rejected. |
| COST-026 | PASS | Same AUC relationship test; cache-write exceeding input is rejected. |
| COST-027 | PASS | Same AUC relationship test; combined input subsets exceeding input are rejected. |
| COST-028 | PASS | Same AUC relationship test; reasoning exceeding output is rejected. |
| COST-029 | PASS | AUC `COST_029_InconsistentTotalIsRejected`. |
| COST-030 | PASS | AUC `COST_030_TokenAdditionOverflowIsRejected`. |
| COST-031 | PASS | AUC `COST_031_CompletedStreamWithoutTerminalBillingEvidenceRemainsUnknown` and `COST_031_AmbiguousStreamingUsageRemainsUnknown`. |
| COST-032 | PASS | AUC `COST_032_UnsupportedCacheWriteEvidenceIsNotZero`. |
| COST-033 | PASS | AUC `COST_033_InvalidStatusRejectsCountsEvenWhenValuesArePresent`. |
| COST-034 | PASS | AUC `COST_034_SuccessfulStreamEnumerationDoesNotCompleteBillingEvidence`. |
| COST-035 | PASS | AUC `COST_035_Through_COST_037_FailedAndInterruptedRequestsRetainUnknownExposure`, failed case. |
| COST-036 | PASS | Same AUC theory, cancelled case. |
| COST-037 | PASS | Same AUC theory, incomplete case. |
| COST-038 | PASS | AUC `COST_038_MissingProviderRequestIdDoesNotEstablishZero`. |
| COST-039 | PASS WITH LIMITATION | AUC `COST_039_SyntheticCacheWriteEvidenceOnlySupportsFormulaTests`; synthetic arithmetic does not establish official provider schema. |
| COST-040 | PASS | AUC `COST_040_ValidIndependentCountsAreNotRewritten`. |
| COST-041 | PASS | AUC `COST_041_Through_COST_045_ContextBandsAndMaximumAreResolvedByInputCount`; short-context band. |
| COST-042 | PASS | Same AUC test, exactly 272,000 input tokens. |
| COST-043 | PASS | Same AUC test, exactly 272,001 input tokens. |
| COST-044 | PASS | Same AUC test, exactly 922,000 input tokens. |
| COST-045 | PASS | Same AUC test, above-maximum input is not priced. |
| COST-046 | PASS | AUC `COST_046_Through_COST_050_MissingOrUnauthorizedPricingCannotProduceAmount`; no matching snapshot. |
| COST-047 | PASS | AUC `COST_047_AmbiguousPricingResolutionCannotProduceAnAmount`. |
| COST-048 | PASS | AUC `COST_048_Through_COST_049_UnauthorizedTierAndRegionAreRejected`; unauthorized fast tier. |
| COST-049 | PASS | Same AUC test, unsupported region. |
| COST-050 | PASS | AUC `COST_046_Through_COST_050`; unsupported currency does not resolve pricing. |
| COST-051 | PASS | AUC `COST_005` for missing reported model and `COST_051` for missing reported tier; neither falls back to requested identity. |
| COST-052 | PASS | AUC `COST_052_Through_COST_054_HistoricalTimeAndSnapshotAttributionAreStable`; historical request time selects its historical snapshot. |
| COST-053 | PASS | Same AUC test; effective-time boundary is exercised. |
| COST-054 | PASS | AUC `COST_009` and `COST_052_Through_COST_054`; immutable pricing identity retained. |
| COST-055 | PASS WITH LIMITATION | AUC `COST_055_ThirtyMinuteRetentionIsSupportedOnlyWithExplicitEvidence`; synthetic evidence only. |
| COST-056 | PASS | AUC `COST_056_TwelveHourRetentionIsUnauthorized`. |
| COST-057 | PASS | AUC `COST_057_MissingRetentionIsNotInferredFromPricing`. |
| COST-058 | PASS | APP `COST_058_DevelopmentEndpointCannotUseLegacyContextFreeCostCalculator`; a throwing legacy calculator is not called. |
| COST-059 | PASS | AUC `COST_059_Through_COST_078_CategoryFormulaPreservesPrecisionAndDoesNotDoubleCount`; ordinary input component. |
| COST-060 | PASS | Same AUC formula test; cached-input component. |
| COST-061 | PASS WITH LIMITATION | AUC `COST_001` / `COST_055`; verified synthetic retention arithmetic only, not provider behavior. |
| COST-062 | PASS | AUC `COST_001`; output component. |
| COST-063 | PASS | AUC `COST_001`; combined supported categories. |
| COST-064 | PASS | AUC `COST_001` and relationship checks; reasoning does not add a second charge. |
| COST-065 | PASS | AUC total-consistency and formula assertions; total tokens are not separately charged. |
| COST-066 | PASS | AUC formula test; cached input is not charged twice. |
| COST-067 | PASS | AUC formula test; cache-write input is excluded from ordinary input. |
| COST-068 | PASS | AUC `COST_003`; complete explicit-zero request is `KnownZero`. |
| COST-069 | PASS | AUC `COST_003`; zero in one category does not make the request zero. |
| COST-070 | PASS | AUC `COST_059_Through_COST_078`; sub-cent amount is retained. |
| COST-071 | PASS | Same AUC formula test; one cached token precision is retained. |
| COST-072 | PASS | Same AUC formula test; twelve-decimal amount is retained. |
| COST-073 | PASS | Same AUC formula test; large context/token input is calculated. |
| COST-074 | PASS | AUC `COST_074_DecimalOverflowHasExplicitInvalidStatus`; no amount on overflow. |
| COST-075 | PASS | AUC formula test; category costs are summed without per-category cent rounding. |
| COST-076 | PASS | AUC `COST_076_MissingRequiredCategoryPreventsCompleteCost`; null total, not a complete cost. |
| COST-077 | DEFERRED | Partial amount support is deliberately absent; missing required categories preserve a null total. No partial amount is labeled complete. |
| COST-078 | PASS BY CONTRACT | `UsageCostRecord` records calculation status and `NotReconciled`; it has no provider-confirmed invoice amount. |
| COST-079 | PASS | AGG `COST_079_Through_COST_083_FinancialRecorderUsesOneIdentityAndRetainsUnknownRecords`; request ID is accounting identity. |
| COST-080 | PASS | Same AGG test; identical duplicate is ignored. |
| COST-081 | PASS | Same AGG test; conflicting duplicate is observable and does not overwrite. |
| COST-082 | PASS | AGG `COST_082_ConcurrentIdenticalSubmissionsAreRecordedOnce`; concurrent duplicates add once. |
| COST-083 | PASS | AGG `COST_079_Through_COST_083`; null-cost record remains stored. |
| COST-084 | PASS | AGG `COST_084_Through_COST_090_OrganizationalDimensionsFilterRecords`; organization filter. |
| COST-085 | PASS | Same AGG test; employee filter. |
| COST-086 | PASS | Same AGG test; execution filter. |
| COST-087 | PASS | Same AGG test; assignment filter. |
| COST-088 | PASS | Same AGG test; provider filter. |
| COST-089 | PASS | Same AGG test; reported-model filter. |
| COST-090 | PASS | Same AGG test; processing-tier filter. |
| COST-091 | PASS | AGG `COST_091_DifferentCurrenciesAreKeptInSeparateSubtotals`. |
| COST-092 | PASS | AGG `COST_092_TimeRangeUsesInclusiveStartAndExclusiveEnd`. |
| COST-093 | PASS | AGG `COST_093_EmptyAggregateHasNoMonetarySubtotalAndNoExposure`. |
| COST-094 | PASS | AGG `COST_094_KnownZeroAggregateIsDistinctFromUnknown`. |
| COST-095 | PASS | AGG `COST_095_Through_COST_096_UnknownExposureDoesNotBecomeACompleteSubtotal`; unknown-only aggregate. |
| COST-096 | PASS | Same AGG test; mixed known and unknown exposure is incomplete. |
| COST-097 | PASS | AGG `COST_097_Through_COST_098_InvalidUnsupportedAndUnauthorizedRemainObservable`. |
| COST-098 | PASS | Same AGG test; unsupported and unauthorized states remain counted. |
| COST-099 | PASS | AGG `COST_099_EstimatedAmountIsNotMixedWithCalculatedSubtotal`. |
| COST-100 | PASS | AGG `COST_100_UnassignedAndContextFreeRecordsRemainInUnfilteredAggregate`. |
| COST-101 | PASS | APP `COST_101_ActualApplicationCompositionSharesFinancialRecorderAndCalculator`. |
| COST-102 | PASS | APP `COST_102_Through_COST_105_RegisteredEmployeeCallsRecordFinancialAttribution`, CTO case. |
| COST-103 | PASS | Same APP theory, SRE case. |
| COST-104 | PASS | Same APP theory, SoftwareEngineer case. |
| COST-105 | PASS | Same APP theory, QAEngineer case. |
| COST-106 | PASS | APP `COST_106_MafToolLoopRecordsOneUnknownFinancialResultPerProviderCall`; two sends yield two financial records. |
| COST-107 | PARTIAL | MAF runtime requests retain execution correlation in MAF/CONC tests and financial records match request scopes. A dedicated workflow-financial attribution assertion is not present. |
| COST-108 | PARTIAL | Assignment correlation is verified in the registered MAF/concurrency flow. A dedicated financial assertion through the DelegationService boundary is not present. |
| COST-109 | PASS | CONC `R1_ConcurrentOutOfOrderRequestsRecordIndependentMetadata`; financial results are correlated to both underlying records. |
| COST-110 | PASS | CONC `R1_CancellationWhileAnotherRequestIsActiveDoesNotLeakToSubsequentRequest`; cancellation and surviving requests have independent financial records. |
| COST-111 | PASS | CONC `R1_InterleavedStreamsRecordIndependentBillingEvidence`; both financial results retain per-request correlation and null cost. |
| COST-112 | PASS | MAF `R1_RegisteredMafToolLoopOverlapsIndependentEmployeeRequest`; subsequent unscoped request remains unassigned in usage and financial records. |
| COST-113 | PASS | APP `COST_113_FinancialRecordingFailureIsExplicitAfterSuccessfulProviderCall` and `COST_113_FinancialCalculationFailureIsExplicitAfterSuccessfulProviderCall`. |
| COST-114 | PASS | APP `COST_114_FinancialFailureDoesNotMaskPrimaryProviderException`. |
| COST-115 | PASS | APP role/tool-loop tests assert synthetic transport send counts; no extra provider calls are made for accounting. |
| COST-116 | PASS | MAF `META_066_through_068_UnauthorizedModelAndGatewayNeverReachTerminalTransport` and existing authorization gate tests. |
| COST-117 | PASS | Existing approved pricing schedule validator and checked-in pricing snapshot tests remain in the full passing suite. |
| COST-118 | PASS | Existing strict synthetic pricing validator tests remain in the full passing suite. |
| COST-119 | PASS | Existing production activation interlock tests and `FIN_HTTP_008_EndpointUnavailableInProduction` remain in the full passing suite. |
| COST-120 | PARTIAL | Exact baseline comparator passed locally and all baseline tests remain passing. Network-isolated CI was not run locally; do not claim its isolation criterion passed. |

## Acceptance note

All rows have an individual evidence-backed disposition. COST-077 is intentionally deferred. COST-107, COST-108 and the network-isolated portion of COST-120 remain partial and must not be reported as fully passed. Official cache-write behavior, production inference, durable exactly-once accounting and invoice reconciliation are not established by this matrix.
