# FIN-PRICING-002E — Estimation contract and assumption policy

## Selected contract

The new application port is `IEstimatedUsageCostCalculator.Calculate(TokenUsageRecord, DateTimeOffset)`. It estimates an already-recorded request only. The existing `IUsageCostCalculator` remains the context-free compatibility estimator; the existing `IActualUsageCostCalculator` remains authoritative for evidence-qualified actual calculation; and `IRequestCostBoundCalculator` remains the separate prospective bound authority.

Modern results use `UsageCostStatus.Estimated` for every priced result, including a zero total. Unpriced results use the existing unpriced status values and contain no monetary amount. No estimate status is converted to `KnownZero`.

`UsageCostRecord.EstimationMetadata` is optional and init-only to preserve existing construction and legacy compatibility. A modern priced result includes `UsageCostEstimationMetadata(PricingModel, Assumptions, Coverage)`. Its only data are an immutable string and enums; it exposes no mutable collection. Existing record fields retain the request/execution/assignment/agent/provider identities, nullable organization identity, employee identity, requested and observed model/tier, pricing tier, snapshot ID, region, currency, request time, calculation time, original `BillingEvidence`, and copied cache-write retention evidence.

## Identity semantics

- `UsageCostRecord.Model` remains the observed model, including null when the provider did not report one.
- `RequestedModel` remains the originally requested identity.
- `EstimationMetadata.PricingModel` identifies the model whose snapshot rates were used.
- `ActualProcessingTier` remains the observed tier, `RequestedProcessingTier` remains the requested tier, and `PricingProcessingTier` identifies the tier used to resolve rates.
- Requested identity is used only when its corresponding observed identity is unavailable. The matching assumption flag is set; observed identity is never fabricated.
- A null organization identity stays null.

## Structured assumptions

`UsageCostEstimationAssumption` has deterministic machine-readable identifiers:

| Identifier | Meaning |
|---|---|
| `RequestedModelUsed` | Observed model was unavailable; requested model selected. |
| `RequestedProcessingTierUsed` | Observed tier was unavailable; requested tier selected. |
| `CachedInputPricedAtOrdinaryRate` | Cached-input count was unavailable; input was priced at the ordinary input rate without changing the recorded evidence. |
| `RecordedUsageMayBeIncomplete` | Execution did not complete normally and recorded usage may be incomplete. |
| `CacheWriteUsageUnavailable` | Cache-write use and any associated charge remain unresolved. |
| `AdditionalBillingDimensionsUnresolved` | Token-derived categories do not establish all provider-billing dimensions. |
| `StreamingTerminalBillingUnavailable` | A streaming result lacks terminal billing evidence. |

Human-readable reasons supplement these identifiers; they are not the only representation of assumptions.

## Coverage classifications

- `SupportedTokenCategories`: the supported token categories used by this estimator were available and priced under the resolved snapshot. It does **not** mean invoice completeness or actual-cost completeness.
- `LimitedTokenDerived`: a recognized category or recorded-usage limitation remains unresolved and is disclosed (for example, unavailable cache-write count, incomplete execution, or missing terminal streaming billing evidence). The result amount is not a guaranteed lower or upper bound.
- `Unavailable`: reserved in the contract vocabulary for an unavailable result. The calculator returns an existing unpriced `UsageCostStatus` and no modern priced metadata instead of attaching `Unavailable` to a monetary result.

## Equality and immutability

`UsageCostEstimationMetadata` is a sealed immutable record with scalar value semantics. `UsageCostRecord.IsFinanciallyEquivalentTo` explicitly compares it, so different assumptions or coverage are not an identical financial duplicate. Existing cache-write retention evidence remains defensively copied by `UsageCostRecord`; no estimation collection was introduced.

`FinancialUsageCostRecordValidator.IsModernEstimateProvenanceVerified` requires modern metadata and recalculates through the supplied authoritative modern estimator using the recorded usage and calculation time. Structural category summation alone is not provenance verification.

## Compatibility and alternatives rejected

Legacy estimates with null `EstimationMetadata` remain structurally valid in existing compatibility paths. They are never reported as modern provenance-verified estimates. The legacy estimator is not silently repurposed, and runtime actual accounting is not switched to estimation.

Rejected designs: a mode-switching actual/estimate/bound calculator; a provider-specific token-arithmetic service; a second pricing catalog; storing assumptions in reason strings only; rewriting observed identity with an assumed value; forecast, invoice, budget, or prospective-request estimates; and expanding aggregation or recorder semantics in this implementation.
