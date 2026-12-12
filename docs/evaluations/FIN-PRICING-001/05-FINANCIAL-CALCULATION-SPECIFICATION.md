# FIN-PRICING-001 — Financial Calculation Specification

**Assessment date:** 2026-12-12

## Financial classifications

| Classification | Meaning | Numeric cost allowed? | Unknown exposure handling |
|---|---|---|---|
| EstimatedRequestCost | Pre-request engineering estimate | Yes, explicitly estimated | Still no provider-invariant upper bound |
| VerifiedRequestCostBound | Fully verified and coverage-complete bound | Yes, only from verified bounds | No estimate used to claim verification |
| ReservedMonetaryAmount | Future owner-accounted reservation | Yes, based on conservative policy | Unknown billing can be reserved conservatively; not implemented here |
| CalculatedUsageCost | Token usage × verified immutable snapshot | Yes | `Calculated` only for complete, supported, consistent usage |
| EstimatedUsageCost | Partial/fallback usage × snapshot | Yes but labeled estimated | No silent zero; preserve reason |
| ProviderReportedExpenditure | Reconciled invoice/provider usage cost | Yes | Separate from calculated cost |
| UnknownCost / UnknownExposure | Missing, ambiguous or unreconciled cost | No, or null | Never normalized to 0; retain PendingReconciliation |
| KnownZeroCost | Authenticated evidence no provider charge | Yes, 0 is valid | Requires explicit reason (`pre-transmission`, Flex resource-unavailable) |
| PendingReconciliation | Provider work may have incurred cost but billing is not established | No numeric final cost | Unknown exposure may remain reserved pending invoice |

## Actual usage formula

For a verified, mutually exclusive Chat Completions usage record:

```text
OrdinaryInputTokens = InputTokens - CachedReadTokens
                    - CacheWrite30mTokens - CacheWrite12hTokens

CalculatedUsageCost = (
  OrdinaryInputTokens * OrdinaryInputRate
  + CachedReadTokens * CachedReadRate
  + CacheWrite30mTokens * CacheWrite30mRate
  + CacheWrite12hTokens * CacheWrite12hRate
  + OutputTokens * OutputRate
) / 1,000,000
```

For GPT-6 Luna short context:

- Ordinary: $0.10/1M
- Cached read: $0.01/1M
- 30m write: $0.125/1M
- 12h write: $0.25/1M
- Output: $0.50/1M

For GPT-6 Luna long context where provider-reported input >272,000:

- Ordinary: $0.20/1M
- Cached: $0.02/1M
- 30m write: $0.25/1M
- 12h write: $0.50/1M
- Output: $0.75/1M

The long-context band applies the entire request. It is not a split of the first 272,000 tokens at low rates and excess tokens at high rates.

Reasoning tokens:

```text
OutputTokens includes reasoning tokens.
CostOutput = OutputTokens * OutputRate / 1,000,000
ReasoningCost = no separate add-on.
```

## Regional modifier

Apply the provider-specific multiplier only after determining the selected processing region and billing category:

```text
RegionalAdjustedRate = BaseRate * 1.10
```

Global, regional, FedRAMP and private inference are separate billing dimensions. Hosted tools are outside this repository's approved model and must not enter this model. FedRAMP is included in research only; it is not activated.

## Pre-request estimated formula

Candidate only:

```text
EstimatedRequestCost = (
  EstimatedInputTokens * HighestApplicableInputRate
  + MaximumOutputTokens * ApplicableOutputRate
) / 1,000,000
```

For GPT-6 Luna Standard short context, using no cache discount:

- $0.10/1M input
- $0.50/1M output

For 16,384 estimated input and 2,048 max output:

```text
Input = 16,384 * $0.10 / 1,000,000 = $0.0016384
Output = 2,048 * $0.50 / 1,000,000 = $0.0010240
Total = $0.0026624
```

This stored result is $0.0026624 before any display or reservation quantization. The stored monetary value retains at least 12 decimal places; no intermediate rounding is permitted.

Highest supported short-context cache-write rate is $0.125/1M, which is higher than uncached input. A cache-safe short-context estimate should use the highest applicable input rate:

```text
16,384 * $0.125 / 1M + 2,048 * $0.50 / 1M
= $0.002048 + $0.001024
= $0.003072
```

Under the approved 12h-not-authorized policy, the highest-authorized long-context 30-minute cache-write rate is $0.25/1M and the long-context output rate is $0.75/1M:

```text
16,384 * 0.25 / 1,000,000 = $0.004096
2,048 * 0.75 / 1,000,000 = $0.001536
Total = $0.005632
```

This is an estimate for the approved long-context policy, not a verified monetary bound.

## Safety-margin comparison

| Policy | Input estimate | Result/strength | Trade-off |
|---|---|---|---|
| Short-context uncached maximum | $0.10*estimated input + output | Optimistic; not cache-write safe | Underestimates writes and long context |
| Short-context highest authorized input category | $0.125*estimated input + output | Conservative within short context | Not a bound for 12h writes or 272,001+ input |
| Highest approved long-context rate | $0.25/1M 30m write plus $0.75/1M output | Conservative for the approved policy | Still not a provider-verified actual-input bound |
| Highest supported context rate | Owner-approved configuration plus uncertainty policy | Conservative for known Luna bands | 12h and regional categories remain excluded unless separately approved |
| Configurable safety margin | Multiply an estimate or add fixed headroom | Useful residual risk policy | Margin can be arbitrary and must be approved; it cannot convert estimate to verified bound |

Recommended policy:

1. Continue to return `Estimated` for byte-based input estimates.
2. Use the highest applicable input rate and applicable output rate for a pre-request estimate.
3. Include 12h write, regional, tier, or long-context only when the selected request is known to authorize or support those categories.
4. Add configurable safety margin only as a reservation/headroom policy, never as a verified bound.
5. Fail closed if the catalog, policy, tier, model or coverage is missing/unsupported.

The 16,384 estimator is not a provider actual ceiling. It cannot guarantee that the request is short context. It should not be presented as a verified monetary upper bound.

## Required validation

- Token counts must be non-negative 64-bit integers or null.
- Input, output, total and detailed categories must be consistent.
- `CachedRead + CacheWrite30m + CacheWrite12h <= InputTokens`.
- `OtherOrdinaryInput = InputTokens - detailed categories` must be >=0.
- `OutputTokens <= MaxOutputTokens` only if a bound is actually enforced and usage source is complete.
- `TotalTokens`, if present, must equal input + output unless official/provider modality semantics demonstrate another formula.
- Cached read and cache-write categories must not overlap.
- `ReasoningTokenCount` must be <= `OutputTokenCount` and must not be added separately.
- Unknown model/tier/category requires `MissingPricing`/`IncompleteUsage`/`UnknownCost`, not fallback to a known value.
- Alias resolution must not silently accept an unknown snapshot or provider billing SKU.
- Price ID must be unique and effective for the usage/request time.
- Provider-effective and organization-effective dates must be valid and ordered.
- Base and modifier rates must be non-negative and within catalog precision.
- Arithmetic must use `decimal` and `checked` operations where possible.
- Maximum cost and token arithmetic must detect overflow.
- Monetary rounding must be explicit (per transaction vs per category vs aggregate). Intermediate calculations must not be rounded. Stored monetary values must support at least 12 decimal places; final invoice display may use fewer places only after preserving the high-precision value. Reservation quantization, if later implemented, must round upward.
- Decimal precision: at least 12 stored decimal places and no floating-point arithmetic. Catalog rates can be exact decimals, and intermediate category sums must preserve at least 12 decimal places.
- Any unsupported category or missing multiplier makes usage cost Estimated or Unknown, depending on whether a base cost is established.

## Missing usage policy

- Missing input or output: `IncompleteUsage`, no numeric cost unless a conservative pre-request estimate is retained separately.
- Missing cached-read count: remain Unknown/Pending Reconciliation unless a separate provider-independent policy establishes a conservative estimate. Do not silently classify the missing count as zero or ordinary input.
- Missing cache-write details: remain Unknown/Pending Reconciliation. A conservative estimate may be retained separately as a reservation or estimated exposure, never as a calculated provider cost.
- Missing actual model/tier: calculate as Estimated only if actual is unknown and requested/model is cataloged; if mismatch can change tier/context/region, UnknownCost is safer.
- Missing pricing: UnknownCost/MissingPricing.

## Unknown and reservation policy

Conservative reservation:

```text
Reservation = EstimatedRequestCost + ConfigurableSafetyMargin
```

If no complete financial assessment exists, reservation may be retained/held until provider usage or invoice reconciliation. But this task does not implement reservations.

At reconciliation:

```text
ProviderReportedExpenditure = provider invoice/usage line item
CalculatedUsageCost = token usage calculation
Variance = ProviderReportedExpenditure - CalculatedUsageCost
```

Do not overwrite provider-reported or calculated values. Preserve both and mark reconciliation status.

## Status transitions

1. `EstimatedRequestCost` exists before transmission.
2. Pre-transmission rejection can become `KnownZero` provider cost only if no transmission is proven.
3. `PendingReconciliation`/UnknownExposure is used after provider transmission or cancellation uncertainty.
4. Complete usage plus immutable snapshot becomes `CalculatedUsageCost`.
5. Partial usage becomes `EstimatedUsageCost` or `PendingReconciliation`, not zero.
6. Provider invoice/usage export becomes `ProviderReportedExpenditure`.

## Numerical example

For 10,000 input, 4,000 cached, 2,000 30m writes, 4,000 ordinary and 1,000 output, short-context Standard:

```text
Ordinary = 10,000 - 4,000 - 2,000 = 4,000
Ordinary cost = 4,000 * 0.10 / 1M = $0.0004
Cached cost    = 4,000 * 0.01 / 1M = $0.00004
30m write      = 2,000 * 0.125 / 1M = $0.00025
Output         = 1,000 * 0.50 / 1M = $0.0005
Total          = $0.00119
```

This is 10,000 input plus 1,000 output token total, with cache categories mutually exclusive.
