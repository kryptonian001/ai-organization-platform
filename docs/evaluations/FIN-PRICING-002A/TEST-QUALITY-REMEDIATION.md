# FIN-PRICING-002A — Test-Quality Remediation

**Assessment date:** 2026-12-12

## Principal deficiency identified

Passing test count was not sufficient evidence. Several predecessor metadata tests completed SDK calls but used broad exception fallbacks or scenario-agnostic assertions. Those tests did not prove the behavior described in their names.

## Corrective actions

| Area | Deficiency corrected | Stronger evidence now required and implemented |
|---|---|---|
| SDK request ID | The call completed, but the response header was not checked | `ClientResult.GetRawResponse().Headers` must contain `x-request-id`; typed `ChatCompletion.RequestId` must be absent |
| Missing cached/reasoning | Tests used permissive null-or-value assertions | Absent details now assert nested SDK detail objects are null; explicit zero asserts zero; negative/inconsistent values assert exact counts |
| Unsupported tier/model | The test only observed a response | Unsupported model asserts the exact model string; unsupported tier asserts exact synthetic enum/string normalization |
| Oversized numeric usage | Used `exception is null || exception is Exception` | Oversized count asserts exact `FormatException`; malformed string usage asserts exact `InvalidOperationException` |
| Cache write | Typed-property reflection was accompanied by weak success assertions | Tests assert no typed cache-write properties exist in SDK usage classes and no M.E.AI AdditionalCounts/UsageDetails keys are present |
| Streaming cancellation | Used `exception is null || OperationCanceledException` | Tests require `OperationCanceledException` whenever cancellation is requested |
| Multiple usage reports | Only asserted at least one usage report | Tests assert exactly two UsageContent reports and application accumulation leaves token usage null in SingleReportOnly ambiguity mode |
| Application cancellation | No exact application cancellation test | Test asserts cancellation exception, no terminal send, and a Cancelled usage record with no usage |
| Unauthorized/gateway | No exact terminal non-send assertion | Test asserts model override rejection, no terminal send, and a Failed usage record; it does not independently establish gateway rejection or the activation interlock |
| Tool-loop correlation | Counted records but not distinct correlation or usage shape | Test asserts exactly two distinct application request IDs and exact synthetic usage on both requests; these are not provider request IDs |

## Regression identity and evidence limits

The original raw and streaming test method names were restored for CI baseline compatibility. The raw-response test now verifies the buffered HTTP JSON, including the synthetic cache-write extension; it does not establish that the adapter's native `RawRepresentation` retains that extension. The historical streaming method name does not establish provider request-ID correlation across updates: it checks model and tier presence and the absence of typed request-ID properties. Gateway rejection, activation interlock, and a stream without the `[DONE]` marker must not be inferred from those test names alone.

The adapter explicit-null case now sends a JSON `null` rather than the omitted-usage fixture. Its assertion allows either a null usage object or a null input count, so it establishes unknown input usage rather than an exact adapter object shape.

The repository comparator was run against the original 790-test CI baseline and a mixed report containing the previous CI run's 748 non-metadata results plus 44 fresh local metadata results: no previously passing test was missing. This is not a fresh full-suite run or a fresh CI result. The previous CI run of 792 tests passed execution but failed comparison due to the two renamed methods.

## Exact observed SDK normalization findings

- Absent `prompt_tokens_details.cached_tokens`: `ChatInputTokenUsageDetails` is null, not a zero-valued typed detail object.
- Absent `completion_tokens_details.reasoning_tokens`: `ChatOutputTokenUsageDetails` is null.
- Explicit cached zero: cached count is `0`.
- Explicit reasoning zero: reasoning count is `0`.
- Negative usage: negative input/output/total values survive in the typed SDK usage object.
- Cached count 11 with input 10: SDK does not reject the inconsistency; values are retained for application validation.
- Reasoning count 2 with output 1: SDK retains the inconsistency for application validation.
- Total 99 with input 10 and output 1: SDK retains the inconsistent total.
- Oversized token count: SDK throws `FormatException`.
- Malformed string usage: SDK throws `InvalidOperationException`.
- Unsupported tier: synthetic `unsupported-tier` is represented by the SDK service-tier string; no provider authorization or billing claim is inferred.

## Acceptance rule

FIN-PRICING-002A metadata architecture is accepted only if:

1. The exact SDK behavior is asserted at Level A.
2. The exact M.E.AI behavior is asserted at Level B.
3. The actual application composition, gateway, recorder and MAF tool loop are asserted at Level C.
4. Missing, malformed and cancellation behavior remains unknown/pending rather than becoming known zero or ordinary input.
5. Unsupported cache-write/request-ID metadata is recorded as unsupported/custom, never fabricated as provider evidence.
