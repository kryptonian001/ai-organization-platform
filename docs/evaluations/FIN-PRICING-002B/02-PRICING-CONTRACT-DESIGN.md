# FIN-PRICING-002B pricing contract design

## Pricing schedule and evidence

The owner-approved Standard Global schedule, in USD per million tokens, is:

| Input-token context | Ordinary input | Cached read | 30-minute cache write | Output |
|---|---:|---:|---:|---:|
| 0 through 272,000 | 0.10 | 0.01 | 0.125 | 0.50 |
| 272,001 through the supported maximum | 0.20 | 0.02 | 0.25 | 0.75 |

The model documentation retrieved during this evaluation specifies 922,000 maximum input tokens. This is separate from the existing 16,384-token request policy ceiling; the latter was not raised. The owner-approved source and retrieval times are recorded in the baseline assessment.

The separate categories are not interchangeable. An absent cache-write measurement is not a zero measurement or an ordinary-input measurement. A catalog price does not establish that the Chat Completions SDK exposes the relevant provider usage metadata. Twelve-hour writes are not authorized. The existing Fast short-context rates remain evidence for estimation only; neither Fast nor Flex/Batch execution is authorized, and regional pricing must not substitute for Global.

## Required semantics

- Pricing identifiers identify immutable snapshots. A later update must not alter an earlier identifier's meaning.
- Provider, exact model, processing tier, region, currency, context and effective interval are dimensions; unknown or mismatched dimensions cannot fall back to another price.
- Context input is a nonnegative integer, with zero distinct from unknown. No arithmetic at the upper boundary may overflow.
- Effective time is `[EffectiveFrom, EffectiveUntil)`; a missing end means no known end. Organization-effective dates and provider-effective dates are different, and an unknown provider-effective date remains null.
- Financial rates use `decimal`, retain at least twelve decimal places and are not rounded to six places. Missing rates differ from explicit zero and must be validated according to the billing profile.
- Cache retention categories and approval/eligibility classifications are explicit. Source verification, owner approval and internal applicability have separate meanings; pricing eligibility is not provider request authorization.
- Nested caller-owned collections must be defensively copied and returned snapshots must not expose mutable state.

## Compatibility

The legacy record and context-free lookup predate these semantics. Existing startup and financial code depend on them, so compatibility must not be mistaken for successful context-aware resolution. See the regression assessment for the exact accepted constraints.
