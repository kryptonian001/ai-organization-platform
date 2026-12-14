# FIN-PRICING-002E — Pricing and estimation implementation

## Pricing selection

`EstimatedUsageCostCalculator` receives `IModelPricingCatalog` through its application constructor and resolves only with `ModelPricingQuery` using the recorded provider, selected pricing model, selected pricing tier, explicit recorded region and currency, recorded input tokens, `TokenUsageRecord.StartedAt`, and `PricingPurpose.Estimation`.

The observed model/tier are preferred. If absent, the requested model/tier may be selected and the corresponding structured assumption is retained. An available but unsupported observed identity is not replaced by a requested identity. Missing both identities is unpriced.

The initial policy requires an explicit region and USD. It accepts snapshots authorized for execution or estimation, but separately rejects unsupported region eligibility and unsupported billing profiles. The existing resolver rejects research-only and unauthorized pricing. An estimation-only Fast snapshot may price an estimate; it does not authorize Fast provider execution. No new region/currency default, rate, snapshot, approval, or provider authorization was introduced.

Missing/ambiguous/unauthorized resolution maps to existing unpriced statuses. The modern path never calls `IModelPricingCatalog.Find` and never uses a legacy price as fallback. It retains the immutable `PricingId` and selected snapshot fields. The request occurrence time, not calculation time, selects historical pricing; changing calculation time does not change that selection.

The checked-in configuration's pricing bands and bounds were inspected. Tests exercise the short-context range through 272,000 tokens, the first long-context token at 272,001, the 922,000 maximum, the above-maximum failure, effective-time handoff, and the estimation-only Fast maximum of 272,000. No new context thresholds were invented.

## Evidence and coverage policy

Input and output counts are required; missing values return an unpriced `IncompleteUsage`. Available total counts must equal input plus output. Negative counts, subset violations, inconsistent available billing evidence, invalid state/source enums, and reasoning greater than output fail closed. Explicit zero is distinct from null/missing evidence. Reasoning is included in output; total tokens are validated and are never charged separately.

If cached-input count is missing, the recorded count/evidence stays missing and input is priced at the ordinary input rate with `CachedInputPricedAtOrdinaryRate`. Known cached usage requires applicable cached pricing. For missing cache-write count, including an explicit unsupported marker with no value, the estimate has `LimitedTokenDerived` coverage, a `CacheWriteUsageUnavailable` assumption, and a null `CacheWriteCost`; it does not represent that missing category as observed zero or claim a spending bound. Unsupported evidence with a populated count is not accepted. A positive cache-write count requires matching verified raw-provider count evidence, explicit matching supported retention evidence, and an authorized matching snapshot rate. Missing retention/rate remains unpriced. Thirty-minute retention is the only supported retention; twelve-hour retention remains unauthorized. Pricing availability is not evidence that the provider used a retention category.

Failed/cancelled/incomplete executions with supported recorded counts may still produce an estimate, with limited coverage and an incomplete-usage assumption. Streaming terminal billing limitations are disclosed. The eight predecessor partial META items remain partial as recorded in `07-SECURITY-FINANCIAL-CONTROLS-AND-LIMITATIONS.md`.

## Arithmetic

For available counts and approved supported token categories:

```text
ordinary input = input - available cached input - available cache-write input
ordinary cost = ordinary input * snapshot input rate / 1,000,000
cached cost = cached input * snapshot cached-input rate / 1,000,000
cache-write cost = cache-write input * authorized retention rate / 1,000,000
output cost = output * snapshot output rate / 1,000,000
total = ordinary + cached + cache-write + output
```

When cache-write usage is missing, no cache-write token amount is fabricated and the separate write category remains unresolved in limited coverage. When its count is explicitly zero, zero write cost is represented. Decimal arithmetic is checked; category values are not rounded to cents. Precision and overflow behavior are tested. No extra charge is computed from reasoning or total tokens.

A successful zero is still `UsageCostStatus.Estimated`, never `KnownZero`. Each estimate is explicitly described as token-derived, not an invoice amount, actual cost, or guaranteed upper bound. No external provider or exchange-rate call is used.
