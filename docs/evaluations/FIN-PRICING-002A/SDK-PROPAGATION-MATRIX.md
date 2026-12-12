# FIN-PRICING-002A — SDK Propagation Matrix

**Assessment date:** 2026-12-12

| ID range | Scenario | Native SDK | M.E.AI adapter | Actual application composition | Result |
|---|---|---|---|---|---|
| META-001-007 | Input/output/total/cached/reasoning/model/tier | Deserializes | Propagates input/output/total/cached/reasoning/model/tier | Preserves through keyed role clients | Verified end-to-end for documented fields |
| META-008 | Provider request ID | Header/transport metadata; no typed ChatCompletion property | No top-level M.E.AI request-ID property | Usage record does not capture request ID | Partially Verified; custom capture required |
| META-009-010 | Cache-write and retention breakdown | No typed Chat cache-write property; raw JsonPatch only | No cache-write UsageDetails/AdditionalCounts propagation | Usage recorder does not receive cache-write fields | Unsupported; custom implementation required |
| META-011-020 | Unknown usage/raw/additional properties | Usage null or absent fields observed | Usage null or partial UsageDetails; RawRepresentation retained | Recorder records unknown or known synthetic usage | Verified observation; not a provider billing guarantee |
| META-021-040 | Missing/malformed/unsupported usage | SDK deserializes, normalizes or throws according to synthetic JSON | M.E.AI preserves partial/unknown response where possible | Usage recorder receives null or token values without silent billing conversion | Unknown remains unknown in evaluation |
| META-041-055 | Streaming usage/model/tier/request ID | Final usage and model/tier native fields observed | UsageContent propagated in final update | Streaming accumulator accepts final usage; missing usage remains unknown | Partial; streaming provider request-ID correlation is unverified |
| META-056-069 | Role clients, MAF tool loop, failure, cancellation, gateway | Synthetic terminal only | Actual role IChatClient chain | Usage recorder and 2-request MAF tool loop have distinct application request IDs | Partial; upstream model rejection does not independently prove gateway or activation-interlock behavior |

These grouped rows summarize selected observations, not proof of every scenario at every level. The historical streaming test name does not verify correlation of the provider response header to updates. A fixture lacking a finish reason is not evidence of a stream without `[DONE]`.

## Native vs end-to-end classification

- Native only: raw/header/request ID, cache-write/retention details not typed.
- Native and exposed: input/output/total/cached/reasoning/model/tier.
- Native but not repository-exposed: reasoning count in TokenUsageRecord and cache-write custom fields.
- Existing extensibility: RawRepresentation, AdditionalProperties, AdditionalCounts, JsonPatch, System.ClientModel pipeline.
- Custom implementation: provider request ID, cache-write/TTL details, provider-reported expenditure.

## Unknown and malformed policy

- Entire usage absent or explicit null: native usage is null. The adapter test allows either null usage or a null input count and therefore establishes unknown input usage, not the exact adapter object shape.
- Missing cached/reasoning fields: SDK leaves absent nested detail objects null; explicit zero fields deserialize to zero; the repository does not infer billing cost from an absent category.
- Negative or inconsistent usage: observed exactly and not converted to a calculated billing cost.
- Oversized numeric usage: SDK throws `FormatException`; malformed string usage throws `InvalidOperationException`.
- Missing cache-write: remains Unknown/Pending Reconciliation.
- Failed/cancelled stream or provider response: unknown/pending or status-specific; no known zero unless explicit evidence exists.
