# FIN-PRICING-002E — EST-001 through EST-090 traceability

Disposition meanings follow the initiative register. Evidence names below refer to `tests/AgentEvaluationTests/Financial/EstimatedUsageCostCalculatorTests.cs` unless a different path is given. The actual full-suite results and limitations are in `06-DETERMINISTIC-TEST-AND-REGRESSION-RESULTS.md`.

| ID | Requirement | Test or inspection evidence | Disposition | Remaining limitation |
|---|---|---|---|---|
| EST-001 | Supported recorded usage produces an estimate | `EST_001_ResolvesApprovedSnapshotAndCalculatesSupportedTokenCategories` | PASS | Token-derived only; not invoice actual. |
| EST-002 | Null usage is rejected | `EST_002_Through_EST_016_RejectsInvalidOrContradictoryRecordedUsage` (`ArgumentNullException`) | PASS | — |
| EST-003 | Empty request ID is rejected | Same test, empty identity case | PASS | — |
| EST-004 | Default request occurrence time is rejected | Same test, default `StartedAt` case | PASS | — |
| EST-005 | Default calculation time is rejected | Same test, default calculation time assertion | PASS | — |
| EST-006 | Missing provider/model remains unpriced | Same test (blank provider); `EST_017_Through_EST_026...` (both model identities missing) | PASS | Unpriced status is an existing `IncompleteUsage`. |
| EST-007 | Missing input remains unpriced | Same test, null input assertion | PASS | — |
| EST-008 | Missing output remains unpriced | Same test, null output assertion | PASS | — |
| EST-009 | Negative counts are rejected | Same test: negative input, output, total, cached, cache-write, reasoning | PASS | — |
| EST-010 | Cached input above input is rejected | Same test, cached subset case | PASS | — |
| EST-011 | Cache-write input above input is rejected | Same test, cache-write subset case | PASS | — |
| EST-012 | Combined cached/write subsets above input are rejected | Same test, combined subset case | PASS | — |
| EST-013 | Inconsistent available total is rejected | Same test, total mismatch case | PASS | — |
| EST-014 | Reasoning above output is rejected | Same test, reasoning relationship case | PASS | — |
| EST-015 | Contradictory billing evidence is rejected | Same test, recorded input/evidence mismatch and invalid evidence cases | PASS | — |
| EST-016 | Missing and explicit-zero evidence differ | Same test, missing cached evidence flag vs explicit cached zero | PASS | The rate assumption can yield equal numeric arithmetic where ordinary rate applies; the distinction is in evidence and assumptions. |
| EST-017 | Observed model is preferred | `EST_017_Through_EST_026...`, reported-model snapshot | PASS | — |
| EST-018 | Missing observed model can use requested model | Same test, requested-model fallback | PASS | — |
| EST-019 | Fallback does not fabricate observed identity | Same test, null `Model`, requested/pricing model retained | PASS | — |
| EST-020 | Unsupported observed model does not fall back | Same test, requested model priced but unsupported observed model supplied | PASS | — |
| EST-021 | Missing both model identities is unpriced | Same test, blank requested and null observed model | PASS | — |
| EST-022 | Observed processing tier is preferred | `EST_027_Through_EST_033...`, Fast observed vs Standard requested | PASS | Fast snapshot is estimation-only. |
| EST-023 | Missing observed tier can use requested tier | `EST_017_Through_EST_026...`, requested-tier fallback | PASS | — |
| EST-024 | Fallback does not fabricate observed tier | Same test, null observed tier retained | PASS | — |
| EST-025 | Unsupported observed tier does not fall back | Same test, unsupported observed tier case | PASS | — |
| EST-026 | Missing both processing tiers is unpriced | Same test, both absent | PASS | — |
| EST-027 | Execution-approved snapshot supports estimate | `EST_027_Through_EST_033...` | PASS | Estimation does not assert execution billing completeness. |
| EST-028 | Estimation-only snapshot supports estimate | Same test, Fast estimation-only snapshot | PASS | — |
| EST-029 | Research-only pricing is rejected | Same test, ResearchOnly case | PASS | — |
| EST-030 | Unauthorized pricing is rejected | Same test, NotAuthorized case | PASS | — |
| EST-031 | Missing snapshot remains unpriced | Same test, legacy-only catalog with no snapshots | PASS | Legacy price deliberately not used. |
| EST-032 | Ambiguous pricing remains unpriced | Same test, `AmbiguousPricingCatalog` fixture | PASS | Catalog itself disallows conflicting snapshots; forced result exercises fail-closed mapping. |
| EST-033 | No legacy lookup fallback | Same test; fake catalog throws from `Find`; legacy-only catalog returns no modern price | PASS | — |
| EST-034 | Short-context pricing resolves | `EST_034_Through_EST_039_ResolvesInclusiveContextBands`, input 0 | PASS | Checked-in context configuration inspected. |
| EST-035 | Exact short maximum resolves | Same test, 272,000 | PASS | — |
| EST-036 | First long-context token resolves | Same test, 272,001 | PASS | — |
| EST-037 | Long-context maximum resolves | Same test, 922,000 | PASS | — |
| EST-038 | Above maximum is unpriced | `EST_038_Through_EST_044...`, 922,001 case | PASS | Existing status is `MissingPricing`. |
| EST-039 | Estimation-only tier context maximum is enforced | `EST_027_Through_EST_033...`, Fast 272,001 input against 272,000 snapshot maximum | PASS | — |
| EST-040 | Unsupported region is rejected | `EST_038_Through_EST_044...` missing-region match; `EST_027_Through_EST_033...` unsupported eligibility case | PASS | No implicit region default. |
| EST-041 | Unsupported currency is rejected | `EST_038_Through_EST_044...`, EUR case | PASS | USD only. |
| EST-042 | Historical request time selects historical snapshot | `EST_038_Through_EST_044...`, request time before second snapshot | PASS | — |
| EST-043 | Effective-time boundary is respected | Same test, request exactly at second snapshot `EffectiveFrom` | PASS | — |
| EST-044 | Selected immutable snapshot ID is retained | `EST_001...` and historical/boundary test | PASS | — |
| EST-045 | Ordinary input formula is correct | `EST_001...` category assertions | PASS | Decimal amounts not rounded. |
| EST-046 | Cached input formula is correct | `EST_001...` cached category assertion | PASS | — |
| EST-047 | Output formula is correct | `EST_001...` output category assertion | PASS | — |
| EST-048 | Supported cache-write formula is correct | `EST_045_Through_EST_066...`, synthetic thirty-minute evidence | PASS | Synthetic only; not provider behavior evidence. |
| EST-049 | Cached input is not double counted | Same test, ordinary and cached categories | PASS | — |
| EST-050 | Cache-write input is not double counted | Same test, ordinary/cached/write category assertions | PASS | — |
| EST-051 | Reasoning does not create another charge | Same test, equal total with and without supported reasoning count | PASS | — |
| EST-052 | Total tokens do not create another charge | Same test group, total equals sum of charged categories | PASS | — |
| EST-053 | Missing cached input uses explicit ordinary-rate assumption | Same test, `CachedInputPricedAtOrdinaryRate` | PASS | Not an upper bound. |
| EST-054 | Missing cached evidence is not rewritten as zero | Same test, original `BillingEvidence.CachedInput.Value` remains null | PASS | — |
| EST-055 | Missing cache-write evidence is unresolved | Same test, missing and explicit unsupported-without-value cases; limited coverage, assumption, null `CacheWriteCost` | PASS | Amount is not a bound. |
| EST-056 | Positive cache-write with missing retention is unpriced | Same test, missing retention case | PASS | — |
| EST-057 | Twelve-hour retention is unauthorized | Same test, TwelveHours case | PASS | — |
| EST-058 | Negative retention evidence is rejected | Same test, negative retention case | PASS | — |
| EST-059 | Synthetic thirty-minute retention uses approved pricing | Same test, matching verified raw evidence and snapshot rate | PASS | Synthetic arithmetic only. |
| EST-060 | Zero estimate remains Estimated | Same test, zero-token estimate | PASS | — |
| EST-061 | Estimate never becomes KnownZero | Same test, explicit status assertion | PASS | — |
| EST-062 | Failed execution preserves qualified coverage | Same test, Failed status | PASS | Coverage is limited; recorded counts may be incomplete. |
| EST-063 | Cancelled execution preserves qualified coverage | Same test, Cancelled status | PASS | Coverage is limited; recorded counts may be incomplete. |
| EST-064 | Additional billing dimensions are disclosed | `EST_001...`, structured assumption assertion and generated reason | PASS | Cannot establish invoice completeness. |
| EST-065 | Twelve-decimal precision is retained | Same arithmetic test, `0.000000123456789012` assertion | PASS | — |
| EST-066 | Arithmetic overflow fails closed | Same arithmetic test, `decimal.MaxValue` rate case | PASS | Returns `ArithmeticOverflow`, null total. |
| EST-067 | Request and organizational correlation is preserved | `EST_001...`; `EST_067_Through_EST_090...` null organization/employee identity | PASS | Null organization remains null. |
| EST-068 | Original billing evidence is preserved | Both modern estimate test methods | PASS | — |
| EST-069 | Original retention evidence is preserved | `EST_045_Through_EST_066...`, positive retention record comparison | PASS | Synthetic evidence only. |
| EST-070 | Assumptions are machine-readable | Assumption enum assertions in estimator tests | PASS | Human reason is supplementary. |
| EST-071 | Estimation metadata is immutable | Contract inspection: sealed record with string/enums and no mutable collection | PASS | Compile-time immutability; records still support non-mutating `with` copies. |
| EST-072 | Equivalent evidence compares deterministically | `EST_067_Through_EST_090...`, independent estimator/catalog using same snapshot | PASS | — |
| EST-073 | Material coverage differences are distinct | Same test, `IsFinanciallyEquivalentTo` with changed coverage | PASS | Equality includes assumption metadata. |
| EST-074 | Calculation time does not change historical pricing | `EST_038_Through_EST_044...`, same usage with later calculation time | PASS | Request-time snapshot retained. |
| EST-075 | Identical inputs produce equivalent estimates | `EST_067_Through_EST_090...`, independent same-snapshot calculator | PASS | — |
| EST-076 | Altered monetary result cannot verify | Same test, altered amount still structurally sums, authoritative recalculation fails | PASS | — |
| EST-077 | Altered pricing ID cannot verify | Same test, changed pricing ID | PASS | — |
| EST-078 | Altered assumptions cannot verify | Same test, altered assumption set | PASS | — |
| EST-079 | Legacy estimates are not modern-verified | Same test, legacy `UsageCostCalculator` result has no metadata and verifier returns false | PASS | Legacy structural compatibility retained. |
| EST-080 | Estimates remain separate from verified actual amounts | Status contracts, actual/estimate tests, and aggregator code inspection (`IsComplete` counts only Calculated/KnownZero) | PASS WITH LIMITATION | Existing estimated subtotal is structural and is not modern-provenance-verified. |
| EST-081 | Estimates never establish complete actual exposure | `UsageCostAggregator.IsComplete` and aggregate completeness construction; predecessor aggregation regression suite | PASS | Recorded-population and process-local limits remain. |
| EST-082 | Actual and KnownZero provenance remains intact | Actual validator/calculator source unchanged in authority; full predecessor suite passed | PASS | Local run is not network-isolated. |
| EST-083 | Duplicate usage protection remains intact | Predecessor duplicate filtering tests plus full 1,139-case run and comparator | PASS | Process-local only. |
| EST-084 | Financial conflict protection remains intact | Predecessor conflict-ordering tests plus full run and comparator | PASS | Durable cross-process conflict detection absent. |
| EST-085 | Actual application composition resolves estimator | `FinancialCompositionTests.EST_DI_006_EstimatorUsesComposedCatalogWithoutProviderCalls` | PASS | Test host uses synthetic settings. |
| EST-086 | Estimator uses approved catalog | Same test compares output snapshot ID against the registered catalog's context resolution | PASS | No second catalog added. |
| EST-087 | Actual runtime does not auto-fallback to estimates | Program/middleware inspection: tracking receives only actual calculator; legacy estimator has no production accounting consumer | PASS | Modern estimate remains opt-in. |
| EST-088 | Conservative request bound is unchanged | `RequestCostBoundCalculator` and its registration untouched; existing BOUND tests and full regression | PASS | Bound is separate from estimate. |
| EST-089 | Estimation-only pricing does not authorize execution | `EST_027_Through_EST_033...`, `ActualUsageCostCalculator` rejects estimation-only Fast snapshot for execution purpose | PASS | Existing provider authorization tests also remain passing. |
| EST-090 | Estimation needs no external provider request | `EST_DI_006...`, test-host external request guard count is zero; calculator is synchronous/local | PASS | No provider expenditure; local tests not network-isolated. |

## Cross-cutting partial/blocking acceptance

The requirements above do not establish provider-confirmed billing, a guaranteed spending bound, independent owner acceptance, or Linux network isolation. Full local regression passed; network-isolated CI remains BLOCKED pending separately authorized CI execution. Independent architectural verification and human acceptance remain outstanding.
