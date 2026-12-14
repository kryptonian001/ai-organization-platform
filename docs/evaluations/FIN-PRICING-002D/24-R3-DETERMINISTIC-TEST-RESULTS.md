# FIN-PRICING-002D-R3 — Deterministic Test Results

## Baseline and final execution

| Measurement | Pre-change baseline | Final R3 |
|---|---:|---:|
| Branch / commit | `feature/FIN-PRICING-002D` / `e9e0121cbadc4800a6105a00528cae243f722f75` | same branch and commit; changes uncommitted |
| Discovered test nodes | 1,062 | 1,096 |
| CTRF executions | 1,070 | 1,104 |
| Passed | 1,070 | 1,104 |
| Failed | 0 | 0 |
| Skipped | 0 | 0 |

Both executions used the repository's deterministic seed (`--seed 12345`). The final CTRF report includes all parameterized executions. The final TRX and CTRF reports and discovery JSON are retained in the session-local `FIN-PRICING-002D-R3-final` evidence directory; they are not repository files.

The full solution rebuild (`dotnet build src\AIOrganizationPlatform.slnx --no-restore -t:Rebuild -v:minimal`) succeeded with 0 errors. It emitted 68 warning lines representing 34 unique xUnit analyzer diagnostic locations. None of the warnings were in changed production or test files. The pre-change Visual Studio build succeeded, but did not expose a warning count; the historical R2 report's warning count is not presented as a newly measured baseline.

The repository comparator's Python script could not run because Python is unavailable in this Windows environment. Its exact passing-name multiset rule was applied to the baseline and final CTRF JSON using PowerShell: 1,070 baseline passing executions were compared, and zero previously passing identities regressed or disappeared. This is an equivalent comparison result, not a claim that `.github/scripts/compare_test_results.py` executed.

## R3 scenario traceability

| Scenario | Test evidence | Result |
|---|---|---|
| R3-001 authentic calculator result | `FinancialCalculationProvenanceTests.R3_001_AuthenticCalculatorResultIsIncludedInVerifiedSubtotal` | Pass |
| R3-002 increased, internally consistent amount | `R3_002_And_R3_003_ConsistentlyChangedAmountIsRejected`, positive data row | Pass |
| R3-003 decreased, internally consistent amount | Same theory, negative data row | Pass |
| R3-004 changed categories, same total | `R3_004_ChangedCategoriesWithUnchangedTotalAreRejected` | Pass |
| R3-005 fabricated pricing identity | `R3_005_FabricatedPricingSnapshotIdentityIsRejected` | Pass |
| R3-006 incorrect context-band rate | `R3_006_IncorrectContextBandPricingIsRejected` | Pass |
| R3-007 incorrect cache-write rate | `R3_007_IncorrectCacheWritePricingIsRejected` | Pass |
| R3-008 fabricated known zero | `R3_008_FabricatedKnownZeroIsRejected` | Pass |
| R3-009 genuine known zero | `R3_009_GenuineKnownZeroIsAccepted` | Pass |
| R3-010 modified billing profile | `R3_010_ModifiedBillingProfileIsRejected` | Pass |
| R3-011 unsupported reconciliation claim | `R3_011_UnsupportedReconciliationClaimIsRejected` | Pass |
| R3-012 default calculation time | `R3_012_DefaultCalculationTimestampIsRejected` | Pass |
| R3-013 differing valid calculation times | `R3_013_DifferentValidCalculationTimesRemainEquivalent` | Pass |
| R3-014 historical snapshot reproduces result | `R3_014_HistoricalSnapshotReproducesOriginalCalculation` | Pass |
| R3-015 newer pricing does not replace historical rate | `R3_015_NewPricingDoesNotReplaceOriginallyApplicableSnapshot` | Pass |
| R3-016 missing historical pricing | `R3_016_MissingHistoricalPricingCannotProduceVerifiedSubtotal` | Pass |
| R3-017 unauthorized historical pricing | `R3_017_UnauthorizedHistoricalPricingCannotProduceVerifiedSubtotal` | Pass |
| R3-018 ambiguous historical pricing | `R3_018_AmbiguousHistoricalPricingCannotProduceVerifiedSubtotal` | Pass |
| R3-019 legacy overload lacks actual provenance | `R3_019_LegacyAggregationCannotAcceptUnverifiedActualAmounts` | Pass |
| R3-020 financial-only overload lacks actual provenance | `R3_020_FinancialOnlyAggregationCannotAcceptUnverifiedActualAmounts` | Pass |
| R3-021 financial-only known zero | `R3_021_FinancialOnlyAggregationCannotAcceptUnverifiedKnownZeroAmounts` | Pass |
| R3-022 estimates stay separate | `R3_022_EstimatesRemainSeparateFromActualSubtotals` | Pass |
| R3-023 missing result remains unresolved | `R3_023_MissingFinancialResultRemainsUnresolved` | Pass |
| R3-024 identical duplicates counted once | `R3_024_IdenticalDuplicateSubmissionsContributeOnceAndRecalculateOnce` | Pass; one authoritative call asserted |
| R3-025 conflicting duplicates visible | `R3_025_ConflictingDuplicateSubmissionsRemainObservable` | Pass |
| R3-026 normalization cannot hide conflict | `R3_026_NormalizationCannotConcealConflictingOriginalSubmissions` | Pass |
| R3-027 attribution filter cannot hide conflict | `R3_027_AttributionFilterCannotConcealSelectedRequestsConflictingSubmission` | Pass |
| R3-028 mixed valid/invalid records | `R3_028_MixedValidAndInvalidResultsIncludeOnlyVerifiedAmounts` | Pass |
| R3-029 original evidence is preserved | `R3_029_AggregationDoesNotModifyOriginalUsageOrFinancialEvidence` | Pass |
| R3-030 actual application DI | `FinancialCompositionTests.FIN_DI_001_ResolvesActualFinancialServices` | Pass; actual calculator and aggregator resolve from registered singletons |
| R3-031 development endpoint verification | `FinancialEndpointTests.FIN_HTTP_001_CalculatedCostReturned`, `FIN_HTTP_009_KnownZeroCostReturned`, and `ActualFinancialApplicationTests.COST_058_DevelopmentEndpointCannotUseLegacyContextFreeCostCalculator` | Pass |
| R3-032 fabricated recorder row at endpoint | `FinancialEndpointTests.R3_032_FabricatedRecordedFinancialResultCannotContributeToEndpointSubtotal` | Pass |
| R3-033 reporting path avoids legacy calculator | `ActualFinancialApplicationTests.COST_058_DevelopmentEndpointCannotUseLegacyContextFreeCostCalculator` with a throwing legacy calculator | Pass; synthetic transport send count is zero |
| R3-034 R2 negative-retention remediation | `UsageCostAggregationTests.InvalidRetentionEvidenceCannotContributeToCalculatedAggregateSubtotal` and existing calculator/shared-validator negative-retention tests | Pass in full suite; R2 production validation was not altered |
| R3-035 repeat aggregation deterministic | `FinancialCalculationProvenanceTests.RepeatedAggregationProducesDeterministicResults` and `FIN_HTTP_001` repeated request assertions | Pass |
| R3-036 network-isolated evaluation / zero external provider requests | The required Linux network-namespace runner was unavailable locally; see isolation limitation below | **Blocked / unverified** |

Additional scenarios passed: missing streaming terminal evidence cannot produce verified actual cost; operational verification exceptions propagate; cancellation propagates; valid/invalid mixed totals, evidence correlation, historic pricing, currency grouping, and financial recorder conflict snapshots remain covered by the full suite.

## Inventory and predecessor assertion changes

Modified test files: `ActualFinancialApplicationTests.cs`, `FinancialCompositionTests.cs`, `FinancialEndpointTests.cs`, `UsageCostAggregationTests.cs`, and `UsageCostAggregatorTests.cs`. Added `FinancialCalculationProvenanceTests.cs`, using the real deterministic `ActualUsageCostCalculator` and approved synthetic `ModelPricingSnapshot` fixtures for arithmetic/provenance scenarios. Existing synthetic provider transport and mock conventions remain in use; no live provider was called.

Changed predecessor assertions are enumerated in report 23. In brief, legacy and financial-only actual subtotals now assert unresolved/no-money outcomes; estimates retain their separate subtotal; currency grouping remains tested; tests whose purpose is verified actual aggregation now supply calculator-generated records and original usage.

Installed test/dependency versions were inspected from project manifests: target framework `net10.0`, xUnit v3 `4.0.4`, `Microsoft.NET.Test.Sdk` `18.12.0`, `Microsoft.Extensions.AI.Abstractions` `11.0.1`, and Microsoft Agent Framework packages `1.28.0`. No dependency was added or changed.

## Network and expenditure evidence

The established `.github/scripts/isolated-dotnet.sh` requires a Linux `sudo unshare --net` namespace and `runuser`. This Windows session has only the `docker-desktop` WSL distribution and no usable Linux test distribution; Python is also unavailable. No commit/push or remote CI run was authorized, so the repository's network-isolated CI procedure could not be invoked. The local deterministic test runs were therefore **not network-isolated**.

No OpenAI or other external inference request was intentionally initiated; application tests use synthetic/mock transports and provider guards. No provider API expenditure was incurred: **$0.00**. Independent process-level network isolation and external-request telemetry remain unverified, so R3-036 is not marked passed.
