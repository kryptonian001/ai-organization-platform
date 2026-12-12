# FIN-PRICING-002C - Deterministic Test Results

Final suite: 895/895 passing. The table uses concrete existing test evidence; unsupported synthetic fields remain not applicable to official provider support.

| Range | Disposition | Concrete evidence |
|---|---|---|
| META-001-003 | Passed | `OpenAISdkBillingMetadataTests.META_001_002_003_004_005_006_007_NativeUsageAndIdentityDeserialize` |
| META-004-007 | Passed | Native SDK identity test and `UsageTrackingChatClient` records |
| META-008-010 | Passed/compatibility | Existing usage/concurrency tests plus init-only record fields and defensive cache-retention copy |
| META-011-016 | Passed | `OpenAIChatClientBillingMetadataTests.META_012_013_014_015_016_018_019_020_EndToEndAdapterPropagation` |
| META-017-022 | Passed/unsupported | Cache-write absence assertions and identity variant tests |
| META-023-028 | Passed | SDK and adapter missing/null/zero usage theories |
| META-029-036 | Passed | Negative, malformed, overflow, and inconsistent SDK/adapter theories |
| META-037-040 | Passed | Cached/reasoning/subset and inconsistent-total cases |
| META-041-045 | Partially verified | `OpenAIRawBillingMetadataTests.R2_RAW_001_through_005_FieldPresenceIsIndependentFromValue`; synthetic only |
| META-046-048 | Blocked official evidence | Cache-write official provider support unavailable; synthetic fixture evidence is unsupported |
| META-049-058 | Passed | Role application acceptance, failure/cancellation, recorder, and MAF tests |
| META-059-072 | Passed/partially | Streaming matrix, no-usage, ambiguity, cancellation, disposal, and terminal-unavailable evidence |
| META-073-075 | Passed/partially | Native response header test and new non-streaming record propagation; completion separate |
| META-076 | Blocked | No verified SDK/adapter streaming request-ID property or existing verified header propagation in direct adapter tests |
| META-077-078 | Passed | Concurrent and out-of-order metadata tests |
| META-079-087 | Passed/partially | Overlap/cancellation/failure/cleanup tests; out-of-order test uses native and overlap response routing |
| META-088 | Partially verified | Real MAF tool-loop test exists; concurrent independent employee checkpoint combination is deferred |
| META-089-094 | Passed/partially | Role clients and real MAF tests; workflow/delegation existing tests |
| META-095-100 | Passed | Security, request limits, pricing validators, baseline suite; network-isolation CI pending commit/push |

## Complete scenario disposition

META-001 through META-100 are covered by the ranges above. META-041-048 and META-076 are intentionally not passed as official provider support. META-088 and network-isolated CI are partially verified or pending. No scenario is marked passed solely from synthetic cache-write content.
