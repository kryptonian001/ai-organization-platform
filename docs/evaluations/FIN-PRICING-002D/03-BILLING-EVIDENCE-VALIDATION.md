# FIN-PRICING-002D - Billing Evidence Validation

`ActualUsageCostCalculator` validates `BillingMetadataEvidence` before resolving pricing or returning a monetary amount. The validation is deterministic and does not use a model or provider SDK response type.

## Enforced rules

- Missing evidence, missing counts, ambiguous status, unavailable evidence, or absent observed provider usage prevents a complete calculated amount.
- Invalid/inconsistent evidence states and unknown enum values produce an explicit invalid result. Values are not silently normalized.
- Explicit zero is accepted for an observed category. A zero in one category does not make the entire request zero.
- Required input, output, total, cached-input and cache-write counts must be present and agree with the recorded usage values.
- Negative counts, token addition overflow, a total not equal to input plus output, cached/cache-write subsets exceeding input, and reasoning exceeding output are rejected.
- Cached input and cache-write input are treated as subsets of input. Reasoning is included in output and is not billed a second time. Total tokens are validated, never charged as a separate category.
- Cache-write evidence must be explicitly available from a verified raw-provider evidence source. A positive cache-write count requires one verified retention category and a matching retention-specific count. Malformed, negative, inconsistent or non-raw retention evidence cannot authorize a charge.
- Only explicitly evidenced thirty-minute retention can be calculated. Twelve-hour retention is unauthorized. Retention is never inferred from the price schedule.
- A successful stream enumeration does not establish terminal billing completeness. If terminal billing status is unavailable, the result stays unknown or unsupported with null total.
- Failed, cancelled and incomplete requests keep unknown exposure unless complete valid evidence independently supports a result. Missing provider request ID does not imply zero exposure.

## Current provider boundary

The existing OpenAI path can record input/output/cached/reasoning metadata, but cache-write usage is explicitly unsupported by the adapter. The financial layer therefore records unsupported/unknown exposure rather than assuming cache-write is zero. Streaming terminal billing evidence also remains unavailable. Synthetic cache-write fixtures are used only to test arithmetic and validation; they do not establish an official provider schema or observed billing behavior.

## Evidence references

`ActualUsageCostCalculatorTests` exercises missing input/output/cache evidence, invalid count relationships, overflow, unknown exposure after failure/cancellation, unsupported cache-write, stream limitations, synthetic cache-write provenance and non-rewriting of valid independent counts. The predecessor's eight partially verified META requirements remain open as accepted limitations: META-024, META-035, META-036, and META-041 through META-045. This work does not resolve them.
