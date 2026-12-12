# FIN-PRICING-002A-R2 Remediation Report

## Overall disposition

R2 technical remediation is implemented and the full deterministic suite passes 816/816. Independent architectural acceptance remains with the reviewing architect. The network-isolation and baseline-comparator procedures could not be claimed without available executable evidence.

## META-001 through META-080 disposition

| Requirement | Classification | Evidence |
|---|---|---|
| META-001 | Verified | `OpenAISdkBillingMetadataTests.META_001_through_007_NativeUsageAndIdentityPropagate` exact counts and identity |
| META-002 | Verified | `OpenAISdkBillingMetadataTests.META_001_through_007_NativeUsageAndIdentityPropagate` |
| META-003 | Verified | `OpenAISdkBillingMetadataTests.META_001_through_007_NativeUsageAndIdentityPropagate` |
| META-004 | Verified | `OpenAISdkBillingMetadataTests.META_001_through_007_NativeUsageAndIdentityPropagate` |
| META-005 | Verified | `OpenAISdkBillingMetadataTests.META_001_through_007_NativeUsageAndIdentityPropagate` |
| META-006 | Verified | `OpenAISdkBillingMetadataTests.META_001_through_007_NativeUsageAndIdentityPropagate` |
| META-007 | Verified | `OpenAISdkBillingMetadataTests.META_001_through_007_NativeUsageAndIdentityPropagate` |
| META-008 | Partially verified | `OpenAISdkBillingMetadataTests.META_008_RequestIdIsTransportHeaderNotTypedChatProperty` |
| META-009 | Unsupported | `OpenAIRawBillingMetadataTests.META_020_064...`; synthetic cache-write field only |
| META-010 | Unsupported | Reflection and adapter absence assertions in cache-write tests |
| META-011 | Verified | Raw response fixture tests |
| META-012 | Verified | `OpenAIChatClientBillingMetadataTests.META_012_..._EndToEndAdapterPropagation` |
| META-013 | Verified | End-to-end adapter propagation test |
| META-014 | Verified | End-to-end adapter propagation test |
| META-015 | Verified | End-to-end adapter propagation test |
| META-016 | Verified | End-to-end adapter propagation test |
| META-017 | Unsupported | `META_017_CacheWriteDoesNotPropagateThroughUsageDetails` |
| META-018 | Verified | End-to-end adapter propagation test |
| META-019 | Verified | End-to-end adapter propagation test |
| META-020 | Verified | `OpenAIRawBillingMetadataTests.META_020_064...` |
| META-021 | Verified | `OpenAIRawBillingMetadataTests.META_021_022...` and adapter variant test |
| META-022 | Verified | Explicit-null and absent usage tests |
| META-023 | Verified | Missing-cached adapter scenario |
| META-024 | Verified | Zero-cached adapter scenario |
| META-025 | Verified | Missing-reasoning adapter scenario |
| META-026 | Verified | Zero-reasoning adapter scenario |
| META-027 | Verified | Negative usage adapter scenario |
| META-028 | Verified | Inconsistent-total adapter scenario |
| META-029 | Verified | Oversized/malformed SDK tests |
| META-030 | Verified | Oversized/malformed SDK tests |
| META-031 | Verified | Oversized/malformed SDK tests |
| META-032 | Verified | `META_032_and_037_LargeAndMalformedNumericValuesAreObserved` |
| META-033 | Verified | Cached/reasoning malformed variants |
| META-034 | Verified | Cached/reasoning malformed variants |
| META-035 | Verified | Cached/reasoning malformed variants |
| META-036 | Verified | Cached/reasoning malformed variants |
| META-037 | Verified | `META_032_and_037_LargeAndMalformedNumericValuesAreObserved` |
| META-038 | Verified | Unsupported model/tier exact identity test |
| META-039 | Verified | Unsupported model/tier exact identity test |
| META-040 | Verified | Unsupported model/tier exact identity test |
| META-041 | Verified | `META_041_through_045_FinalStreamingUsagePropagatesNativeFields` |
| META-042 | Verified | Final streaming usage test |
| META-043 | Verified | Final streaming usage test |
| META-044 | Verified | Final streaming usage test |
| META-045 | Verified | Final streaming usage test |
| META-046 | Verified | R2 stream matrix 002/003/004 |
| META-047 | Verified | `META_047_MultipleUsageReportsAreObservedByApplicationAccumulator` |
| META-048 | Verified | R2 cancellation streaming tests |
| META-049 | Verified | R2 partial-stream cancellation test |
| META-050 | Verified | R2 streaming cancellation tests |
| META-051 | Verified | `META_051_MalformedStreamingUsageIsNotInvented` |
| META-052 | Verified | R2 stream matrix missing usage and missing DONE |
| META-053 | Verified | `META_053_054_55_ModelTierAndRequestIdAcrossUpdates` |
| META-054 | Verified | Streaming model/tier update test |
| META-055 | Verified | Streaming request-ID is not typed; classified unverified |
| META-056 | Verified | Role matrix in application acceptance test |
| META-057 | Verified | Role matrix in application acceptance test |
| META-058 | Verified | Role matrix in application acceptance test |
| META-059 | Verified | Role matrix in application acceptance test |
| META-060 | Verified | `META_060_through_061_RealMAFToolLoopCorrelatesTwoProviderRequests` |
| META-061 | Verified | Two-request MAF tool-loop correlation test |
| META-062 | Verified | Failure gateway test |
| META-063 | Verified | `META_063_CancellationBeforeTerminalTransmissionRecordsCancelledUnknownUsage` |
| META-064 | Verified | Raw cache-write presence tests |
| META-065 | Deferred | Streaming request-ID correlation remains unimplemented |
| META-066 | Verified | `META_066_through_068_UnauthorizedModelAndGatewayNeverReachTerminalTransport` |
| META-067 | Verified | Same test asserts terminal send count zero |
| META-068 | Verified | Runtime settings remain effective in unauthorized/failure tests |
| META-069 | Verified | Estimated usage tests preserve actual provider usage in `Security/InputBoundApplicationAcceptanceTests.cs` |
| META-070 | Deferred | Provider monetary expenditure unavailable |
| META-071 | Deferred | Invoice reconciliation unavailable |
| META-072 | Deferred | Durable metadata persistence unavailable |
| META-073 | Blocked | Live provider identity not evaluated without external inference |
| META-074 | Unsupported | Cache-write official provider schema not verified |
| META-075 | Unsupported | TTL breakdown official provider schema not verified |
| META-076 | Deferred | Streaming provider request-ID remains unverified |
| META-077 | Verified | R2 concurrent metadata isolation tests |
| META-078 | Verified | R2 out-of-order/cross-stream tests |
| META-079 | Verified | R2 failed-request isolation test |
| META-080 | Verified | Full suite passed 816/816; baseline comparator unavailable and no success claimed |

## FPM-SRC finding closure matrix

| Finding | Original deficiency | R1 remediation | R2 remediation | Exact supporting test | Final disposition | Remaining limitation |
|---|---|---|---|---|---|---|
| FPM-SRC-001 | Incomplete SDK metadata coverage | Initial SDK and adapter tests | Exact identity/raw/concurrency coverage retained | `OpenAISdkBillingMetadataTests`, `OpenAIChatClientBillingMetadataTests` | Verified | Live provider evidence remains unavailable |
| FPM-SRC-002 | Unsupported model/tier identity weak | Existing broad usage assertion | Exact returned model/tier and exact unsupported-tier normalization | `R2_005_IdentityIsObservedNotInferred` | Verified | Middleware normalization is synthetic only |
| FPM-SRC-003 | Request-ID not typed | Header test/reflection | Transport header plus internal GUID concurrency evidence | `META_008_RequestId...`, concurrency tests | Partially verified | Streaming request-ID correlation deferred |
| FPM-SRC-004 | Raw cache-write semantics incomplete | Raw positive field test | Absent/zero/null/positive/invalid independent cases | `R2_RAW_001_through_005_FieldPresenceIsIndependentFromValue` | Verified | Synthetic field, not official provider schema |
| FPM-SRC-005 | Concurrent response correlation weak | FIFO baseline preserved | Opt-in marker-based request-specific factory | `R2_CONC_001...005` | Verified | R2-CONC-006 tool-loop concurrency classified by composition evidence |
| FPM-SRC-006 | Cancellation boundaries nondeterministic | Basic cancellation tests | Terminal/partial/cleanup/concurrent checkpoints | R2 cancellation tests | Verified | Partial stream test uses a synthetic stream |
| FPM-SRC-007 | Security mapping incomplete | Existing accepted security tests | Exact mapping in this report and existing test inventory | `META_066...069` and security acceptance tests | Verified | No provider inference |
| FPM-SRC-008 | Streaming DONE fixture always present | Historical fixture compatibility | Independent usage/finish/DONE builder plus six scenarios | `R2_STREAM_001_through_006...` | Verified | No premature-transport-disconnect fixture; not required in R2 scenarios |
| FPM-SRC-009 | FIFO concurrency unsafe | Queue behavior retained | Marker factory and out-of-order/streaming/failure tests | `BillingMetadataConcurrencyTests` | Verified | MAF concurrent tool-loop scenario remains covered only by existing real MAF test |
| FPM-SRC-010 | Evidence documentation incomplete | Initial R1 docs | This complete R2 report and required evidence inventory | All R2 documents | Verified | Final full-suite/comparator evidence pending |

## R2-006 security mapping

| Requirement | Exact source | Exact test method | Parameterized cases | Asserted behavior |
|---|---|---|---|---|
| META-066 | `BillingMetadataApplicationAcceptanceTests.cs` | `META_066_through_068_UnauthorizedModelAndGatewayNeverReachTerminalTransport` | gpt-4o override | InvalidOperationException, no provider usage |
| META-067 | Same file | Same method | gpt-4o override | Terminal send count exactly zero |
| META-068 | Same file and `META_062_through_069...` | Both | failure/runtime interlock | Runtime model/tier remains configured |
| META-069 | `Security/InputBoundApplicationAcceptanceTests.cs` | `EstimatedRequestRecordsProviderUsageAndPreservesCorrelation`, `EstimatedRequestWithoutReportedUsageKeepsUsageUnknown` | estimated streaming/non-streaming variants | Estimated input does not replace provider actual usage |

## R2 stream observations

All six independently controlled fixtures passed. When `[DONE]` was absent, the SDK and application accepted the stream as successful where final usage/finish reason conditions were otherwise represented. The application therefore marks a stream Completed even without `[DONE]`; missing usage remains null/unknown.

## R2 cancellation observations

- R2-CANCEL-001: exactly one send and one Cancelled record, final usage null.
- R2-CANCEL-002: partial content was observed, cancellation propagated, and usage remained unknown.
- R2-CANCEL-003: second request completed with distinct usage and no duplicate record.
- R2-CANCEL-004: concurrent active request retained its own usage while the cancelled request remained Cancelled.

## R2 concurrency observations

The request-specific factory matched requests by marker and passed same-client, keyed-employee, out-of-order, streaming, and failed-request isolation tests. R2-CONC-006 remains composition-backed through the existing MAF tool-loop test, not a new concurrent MAF-provider test, because no production composition change is authorized.

## Raw metadata observations

Absent, explicit zero, positive, explicit null, and invalid numeric cache-write states passed exact raw JSON presence/value checks. The IChatClient UsageDetails/AdditionalCounts path did not promote cache-write metadata.

## Unsupported identity observations

Missing model returned null. Missing tier remained absent. Unsupported model returned `unsupported-synthetic-model`. Unsupported tier normalized to `Unsupported:unsupported-tier`; no provider authorization or provider identity was inferred.

## Evidence inventory and predecessor acceptance

Existing FIN-PRICING-001 documents under `docs/evaluations/FIN-PRICING-001/` and existing FIN-PRICING-002A evidence remain in the evidence inventory. Owner acceptance evidence must be linked from the final git-evidence record if present in the repository.

## Git ignore and evidence staging

Do not modify `.gitignore`. If evidence files are ignored, stage them explicitly with:

```shell
git add -f docs/evaluations/FIN-PRICING-002A/01-SDK-VERSION-VERIFICATION.md
git add -f docs/evaluations/FIN-PRICING-002A/02-METADATA-PROPAGATION-MATRIX.md
git add -f docs/evaluations/FIN-PRICING-002A/03-DETERMINISTIC-TEST-RESULTS.md
git add -f docs/evaluations/FIN-PRICING-002A/04-METADATA-LOSS-ASSESSMENT.md
git add -f docs/evaluations/FIN-PRICING-002A/05-ARCHITECTURE-RECOMMENDATION.md
git add -f docs/evaluations/FIN-PRICING-002A/06-IMPLEMENTATION-HANDOFF.md
git add -f docs/evaluations/FIN-PRICING-002A/07-REGRESSION-MAPPING.md
git add -f docs/evaluations/FIN-PRICING-002A/08-EVALUATION-REPORT.md
git add -f docs/evaluations/FIN-PRICING-002A/09-R2-REMEDIATION-REPORT.md
```
