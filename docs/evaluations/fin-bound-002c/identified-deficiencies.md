# FIN-BOUND-002C Identified Deficiencies

These findings concern evaluation evidence and explicit boundary limitations. The report does not claim a confirmed production transport bypass. No fixes or tests were added during evaluation.

## Medium — Direct-access tests accept unrelated exceptions

`tests/AgentEvaluationTests/Usage/ProcessingTierCompositionIntegrationTests.cs:364-384` and `:399-426` use `Assert.ThrowsAnyAsync<Exception>` for direct non-streaming and streaming access, then check only that the synthetic handler saw no request. A setup, serialization, configuration, or unrelated provider exception occurring before the mandatory gate can satisfy those assertions. Therefore these tests do not independently prove that missing authorization caused rejection.

**Recommended evidence:** assert `ProviderRequestRejectedException` (and its missing/unavailable-authorization reason), assert zero terminal-handler sends, and verify one failed usage record when exercising the usage-tracked path. Retain a separate decorator-direct test if the underlying SDK adapter is intentionally tested without usage tracking.

## Medium — Envelope and payload cases are partly inspection-only

`OpenAIRequestValidator` enforces content type and encoding (`src/AI.OpenAI/Transport/OpenAIRequestValidator.cs:65-81`), the 4 MiB body limit is enforced in `OpenAIRequestGateHandler` (`:9-10, 40-59`), and the validator recursively rejects duplicate JSON properties (`OpenAIRequestValidator.cs:333-356`). Existing synthetic gate tests do not exercise:

- An overridden `Host` header (accepted exact host versus rejected foreign host / port).
- Non-JSON content type and non-empty `Content-Encoding`.
- Body sizes at the limit, above it, and unknown-length/streaming content above the limit, each with a zero-send assertion.
- Duplicate properties at a nested object level.
- Unsupported content part and non-function tool types.
- A `stream` value that conflicts with the authorization mode.
- A generic unknown root property distinct from `n` (the current `n:2` case does exercise the unknown-property mechanism).
- An exact request-envelope/payload assertion at the terminal handler after validation. The current byte equality test verifies the payload for one valid body, not the full envelope/headers.

**Recommended evidence:** add table-driven synthetic gate cases, assert the rejection type/reason and zero handler calls; for accepted requests compare the exact outgoing URI, method, relevant headers and payload bytes.

## Medium — SDK/options and raw transport paths are not exercised end-to-end

The keyed-client factory rejects host-provided non-null `OpenAIClientOptions.Transport` and noncanonical `Endpoint`, then constructs new options with an explicit canonical endpoint, gated transport and zero SDK retries (`src/AI.OpenAI/OpenAIServiceCollectionExtensions.cs:74-105`). No focused test proves that each hostile host option fails before the terminal handler is invoked. `GATE_COMP_002` checks only `IChatClient.GetService(typeof(ChatClient))`; it does not enumerate service-provider resolution or call the configured `OpenAITransportFactory` transport through a raw SDK client.

**Recommended evidence:** create DI-level tests for a replacement transport and endpoint; assert exact rejection and zero sends. Build a raw SDK client using only the factory-provided gated transport and verify no authorization yields the specific rejection and zero terminal sends. Verify the SDK type is not directly registered in DI and the normal adapter's `GetService` does not reveal it.

## Medium — Authorization lifecycle edge cases lack dedicated tests

Core one-shot, expiration, disposal, atomic consumption, independent scopes and inherited-state revocation are covered in `ProviderRequestAuthorizationTests`. Source supports nested scopes and safe out-of-order disposal via a saved previous state plus state-local revocation (`ProviderRequestAuthorizationContext.cs:58-72`), but no tests cover nested scopes, out-of-order disposal, child behavior after consumption, or creating a fresh authorization with a previously used `RequestId`.

`TryConsume` is atomic only for the current in-memory state; there is no persistent/global used-ID registry. A caller that can invoke the public `BeginScope` with a reused ID can create a fresh consumable state. Normal application issuance uses a new `Guid`, but this is not a durable replay defense and should not be described as one.

**Recommended evidence:** deterministic nested/out-of-order scope cases; inherited child checks after consumption and after revocation; explicit same-ID recreation test documenting intended semantics. If IDs are intended to be non-reusable across scopes, enforce and test that invariant.

## Medium — Streaming authorization/usage linkage is not directly observed

`UsageTrackingChatClient` wraps only the first `MoveNextAsync` in the authorization scope, nulls the authorization before that await, and yields updates after leaving the scope (`src/Agents.Runtime/Middleware/UsageTrackingChatClient.cs:171-201, 249`). This is a sound source-level shape, and synthetic streaming/error/cancellation scenarios pass, but there is no test that observes `Current` while control is between yielded updates, verifies exactly one authorization is issued, or covers early enumerator disposal through the full real provider chain.

No test captures the authorization request ID at the gate and compares it with `TokenUsageRecord.RequestId`; the source passes the same local value to both creation and `RecordUsage` (`UsageTrackingChatClient.cs:39, 53-57, 95-106, 117, 146-150, 291-305`). Execution and assignment IDs are likewise copied from one context but are not checked against the authorization at the gate. Gate rejection itself is not asserted to produce a failed usage record; current bypass tests omit usage assertions.

**Recommended evidence:** instrument a synthetic gate/authorization context, inspect authorization before the first send and between multiple yields, cancel and early-dispose after the first update, then assert one authorization, no authorization at caller yield points, one usage row, matching request/execution/assignment IDs, null token counts and preserved primary exception.

## Low — Redirect policy is source-verified, not behavior-tested

Production registers `SocketsHttpHandler { AllowAutoRedirect = false }` (`OpenAIServiceCollectionExtensions.cs:52-58`). No deterministic test returns a redirect response and proves that a second destination is not contacted. Test hosts replace the terminal handler with synthetic handlers, so their runs do not exercise the production socket handler's redirect setting.

**Recommended evidence:** isolate the handler factory/configuration or test its options and assert a synthetic 3xx is returned without a follow-up send. Keep that test offline.

## Security limitations that remain outside FIN-BOUND-002C

- The authorization context and provider transport live in one process. A separate caller can create its own `HttpClient`, SDK transport, use reflection, change service registration before construction, or access process credentials; no process-wide sandbox/network/credential isolation is established.
- `IProviderRequestAuthorizationContext.BeginScope` accepts a caller-created authorization record; there is no signed issuer or principal-level proof. It is a trusted in-process coordination mechanism, not a hostile-code boundary.
- No verified input-token bound, complete provider billing coverage, atomic monetary budget reservation, persistent financial enforcement, or agent function-tool authorization is established.
- SDK retry count is set to zero, but this does not prove the absence of all lower-level connection replay/retry behavior in every runtime/transport version.

## No observed live activity

Test HTTP handlers were synthetic or rejecting; no live provider call was made and expenditure was $0.00. The synthetic handler invocation in a test represents a simulated provider request, not network egress.
