# FIN-PRICING-002D - Pricing Resolution and Calculation

## Pricing resolution

The actual-cost path resolves through `IModelPricingCatalog.Resolve(ModelPricingQuery)` using the recorded provider, reported model, reported processing tier, explicit pricing region and currency, observed input-token count, request occurrence timestamp (`TokenUsageRecord.StartedAt`), and `PricingPurpose.Execution`. It does not fall back to requested model/tier, latest pricing, current calculation time, or legacy `Find` behavior. Missing or ambiguous context produces an unpriced result. The selected immutable snapshot ID, region, currency, tier and billing profile are retained in the result.

The approved catalog and its startup validation remain unchanged. The application composition explicitly supplies `Global` region and `USD` currency; absent dimensions in context-free/manual records remain absent. No rate is hard-coded into the calculator, no pricing schedule was modified, and no currency conversion is performed.

## Supported calculation

For complete evidence and the supported standard text-token profile:

```text
ordinary input = input - cached input - cache-write input
ordinary cost = ordinary input * input rate / 1,000,000
cached cost = cached input * cached rate / 1,000,000
cache-write cost = verified retention count * authorized retention rate / 1,000,000
output cost = output * output rate / 1,000,000
total = ordinary + cached + cache-write + output
```

Reasoning is included in output; total tokens are not an independent charge. A cache-write cost is calculated only with verified matching 30-minute retention evidence. The 12-hour category remains unauthorized.

## Precision policy

- Monetary values use `decimal`; no `float` or `double` is used.
- Rates are per million tokens. Division uses decimal arithmetic and retains representable precision; category costs are not rounded individually.
- Per-request totals and aggregate subtotals are not rounded to cents. Legitimate sub-cent and twelve-decimal amounts are retained.
- Aggregation sums are decimal and checked; arithmetic overflow throws explicitly rather than returning a fabricated amount. Per-request monetary overflow returns `ArithmeticOverflow` with null amount.
- This service applies no display rounding. Consumers must treat API decimals as authoritative and any future display-only rounding must not feed back into accounting.

No partial-cost lower/upper bound is inferred. When a required category is unavailable, the request total is null. No amount is represented as an invoice charge or reconciled provider bill.
