# FIN-PRICING-002E FIA — Consumer trust boundary and aggregate deferment

## Production consumer inventory

| Surface | Observed use | FIA classification |
|---|---|---|
| `IUsageCostCalculator` / `UsageCostCalculator` | Registered for compatibility; no production accounting or reporting path invokes it | Compatibility-only; not an actual or policy input |
| `IEstimatedUsageCostCalculator` / `EstimatedUsageCostCalculator` | Registered against the existing pricing catalog; no automatic runtime or endpoint invocation | Standalone estimated reporting capability; opt-in only |
| `IActualUsageCostCalculator` / `ActualUsageCostCalculator` | Runtime usage tracking and authoritative actual-result recalculation | Actual accounting and validation authority |
| `IUsageCostAggregator` / `UsageCostAggregator` | Used by the development financial reporting endpoint | Reporting; actual amounts are recalculated through the actual calculator |
| `EstimatedSubtotal` | Structural subtotal of records carrying `Estimated` status; may include legacy estimates | Informational estimated reporting only; not modern-provenance-verified |
| `RecordFinancial` | Runtime writes the result produced by the actual calculator; recorder applies duplicate/conflict handling | Actual accounting record path; not modified to accept estimate records |
| `IRequestCostBoundCalculator` / `RequestCostBoundCalculator` | Separate bound service with approved policy and verified limits | Prospective maximum-exposure authority; no estimator output is substituted |

## Aggregate behavior and current exposure

The aggregator separates `EstimatedSubtotal` from `CalculatedSubtotal`. Estimated records do not increment actual calculated/known-zero counts and do not establish `CompleteFinancialExposureKnown`, `AllRequestsCalculated`, or a conservative maximum. Actual calculated and known-zero records are verified using the authoritative actual calculator. Modern estimate provenance verification remains standalone and is not wired into the estimated aggregate subtotal.

The development endpoint is informational and development-only. Runtime tracking still calls `IActualUsageCostCalculator` and records that result; it does not call either the legacy estimator or modern estimator. No current production producer was found that writes modern estimate results to the financial recorder. No production consumer uses estimated amounts for provider authorization, policy authorization, budget reservation, spending enforcement, or request bounding. The legacy estimator registration remains compatibility-only.

A structurally valid but fabricated or legacy estimate could be included in the existing estimated subtotal if a future/direct caller supplies it. That subtotal therefore must not be interpreted as authoritative verified estimated exposure. This residual risk is expressly retained and is not silently accepted as owner approval.

## Deferment disposition

The existing FIN-PRICING-002E decision to defer a distinct provenance-verified estimated subtotal remains supportable under the observed consumer inventory, because there is no current production financial decision consumer for the structural subtotal. No aggregate contract, recorder, or endpoint expansion was authorized or performed.

This is a technical disposition only, not human-owner approval. Before any future trusted estimated-reporting or financial-decision integration, the owner must approve a separately identified estimate result contract, authoritative provenance verification at the consuming trust boundary, explicit labeling/coverage semantics, and tests proving estimates cannot satisfy actual completeness or prospective-bound requirements. Budgeting, reservation, enforcement, and actual accounting remain out of scope.
