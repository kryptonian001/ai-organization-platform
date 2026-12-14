# FIN-PRICING-002E FIA — Monetary arithmetic and pricing review

## Formula and snapshot selection

The estimator continues to resolve an immutable snapshot through the existing `IModelPricingCatalog.Resolve` with estimation purpose, recorded provider/model/tier/region/currency, request time, and input-token context. Observed identities remain distinct from requested fallback identities and the pricing identity. Request time selects the historical snapshot; calculation time is retained for provenance but does not change historical pricing. Estimation-only pricing still cannot authorize provider execution.

The token-derived formula remains:

```text
ordinary input tokens = input - evidenced cached input - recorded cache-write input
ordinary input cost = ordinary tokens * snapshot input rate / 1,000,000
cached input cost = evidenced cached tokens * snapshot cached rate / 1,000,000
cache-write cost = positively evidenced write tokens * authorized retention rate / 1,000,000
output cost = output tokens * snapshot output rate / 1,000,000
total = ordinary + cached + cache-write + output
```

When cached-input evidence is absent, the estimator does not apply the discounted cached rate. It prices the input at the ordinary rate, preserves the recorded cached count and original (possibly absent) evidence, and records `CachedInputPricedAtOrdinaryRate`. Reasoning is included in output, not billed as a separate category; total tokens are consistency-checked, not charged separately. Checked decimal arithmetic, high precision, and overflow fail-closed behavior are retained.

## EST-001–EST-090 reconciliation

The original individual EST-001–EST-090 table remains unchanged in `../05-EST-001-090-TRACEABILITY.md`. FIA reran the estimator-specific cases and the full suite. Existing formulas, context limits, approved rates, currencies, authorization, historical selection, and snapshot resolution tests remain passing. The one policy refinement is that discounted cached pricing depends on available cached-input evidence rather than merely a populated cached count; this is covered by `FIA_REPRESENTATION_UnverifiedCachedCountUsesOrdinaryRateWithoutRewritingUsage`.

No pricing rate, retention approval, context boundary, snapshot effective date, or provider execution authorization was changed. No price lookup fallback or provider/exchange-rate call was introduced.

## Representation checks

The serialization regression round-trips an estimated record with null cached/cache-write evidence and null cache-write cost while preserving structured assumptions, `LimitedTokenDerived` coverage, `Estimated` status, null observed model, and pricing-model provenance. Unknown evidence remains null; an estimated monetary zero remains `Estimated`, distinct from evidence-qualified actual `KnownZero`. No estimated amount is treated as an invoice charge or a bound.
