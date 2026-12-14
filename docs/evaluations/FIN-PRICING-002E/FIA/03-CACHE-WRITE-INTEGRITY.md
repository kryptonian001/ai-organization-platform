# FIN-PRICING-002E FIA — Cache-write integrity

## Positive cache-write pricing rule

A positive cache-write amount is produced only when all of the following hold:

1. `CacheWriteTokens` is a positive recorded count.
2. The overall cache-write evidence item is `Available`, equals that count, and has source `VerifiedRawProviderResponse`.
3. Exactly one retention category is supplied and its evidence is `Available`, equals the overall count, and has source `VerifiedRawProviderResponse`.
4. The retention identifier is the canonical authorized `ThirtyMinutes` value.
5. The selected immutable pricing snapshot contains the authorized retention price.

No retention pricing amount is inferred from pricing availability alone. Twelve-hour retention remains unauthorized. Synthetic evidence is used only to exercise deterministic arithmetic and contract validation; it does not establish a provider's official cache-write schema or retention attribution.

## Acceptance matrix

| Scenario | Final disposition | Evidence |
|---|---|---|
| Matching positive count, overall raw-provider evidence, matching 30-minute evidence, approved rate | Estimated cache-write category | `FIA_CACHE_PositiveCacheWriteRequiresQualifyingOverallEvidence`; `EST_045_Through_EST_066_ComputesCacheWriteAndExplicitlyLimitsUnknownCategories` |
| Positive count with absent metadata object or absent cache-write item | Unpriced | FIA cache-write matrix |
| Positive count with unavailable/unsupported overall evidence | Unpriced | FIA cache-write matrix |
| Positive count with wrong evidence source or mismatching overall value | Unpriced | FIA cache-write matrix |
| Positive count with missing, unavailable, mismatched, or unsupported retention evidence | Unpriced | FIA cache-write matrix |
| Unsupported retention identifier | Unpriced | FIA cache-write matrix |
| Twelve-hour retention | Unauthorized | Existing EST-045–066 regression |
| Missing authorized retention rate | Unsupported pricing; null total | FIA cache-write matrix using a valid estimation-only snapshot without a write rate |
| Negative retention evidence | Invalid usage | Existing EST-045–066 regression |
| Positive retention evidence with overall count zero or unavailable | Invalid usage | FIA cache-write matrix |
| Explicit unsupported cache-write marker with no recorded value | Limited estimate; cache-write amount null | Existing EST-045–066 and FIA provenance replay |
| Missing cache-write usage | Limited estimate; unresolved category and null `CacheWriteCost` | Existing EST-045–066 |
| Explicitly available zero | Estimated status with zero category; never `KnownZero` | EST-045–066 |
| Recorded zero with the optional evidence item absent | Recorded zero remains distinct from explicit unavailable evidence; estimated zero category is retained with the original evidence item still null | FIA cache-write matrix |
| Explicit unavailable/unsupported evidence paired with a populated count, including zero | Rejected | FIA token-evidence state matrix |

The distinction in the recorded-zero row is intentional: the estimator preserves the actual recorded value and the missing evidence item, does not claim that provider billing evidence verified zero, and does not create a positive cache-write charge. By contrast, an explicit unavailable/unsupported item with a populated count is contradictory and rejected.

## Unknown categories and bounds

When cache-write usage is null, `CacheWriteCost` remains null and metadata carries `CacheWriteUsageUnavailable` with `LimitedTokenDerived` coverage. The numeric estimate does not include an invented cache-write token count and is neither a lower nor an upper bound. An estimate cannot substitute for `IRequestCostBoundCalculator` or `MaximumTotalCost`.

No pricing rate, snapshot, retention authorization, actual-cost evidence rule, provider contract, endpoint, recorder behavior, or persistence mechanism was changed.
