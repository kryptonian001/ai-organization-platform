# FIN-BOUND-002C-R1 Transport Security Assessment

## Scope and evidence boundaries

This assessment covers the configured OpenAI application transport path and deterministic synthetic HTTP execution. It does not claim process-wide isolation. Provider API requests are not made; the production handler is only instantiated and inspected.

## Verification matrix

| Area | Evidence | Result / boundary |
|---|---|---|
| Canonical destination and Host | `GATE_R1_001`–`003`, existing destination theory, `GATE_R1_016`–`017` | Canonical host accepted. Foreign host, explicit port, wrong scheme/host/path/query, fragment, and user info rejected before terminal send. |
| Method and framing | Existing method tests, framing regressions | POST required. Transfer-Encoding and Trailer are rejected. Content-Length is read from content headers, parsed as a single valid value, compared with actual bytes, and never forwarded as an unverified declaration. |
| Content metadata | `GATE_R1_004`–`005` | Only JSON media type; nonempty content encoding rejected. |
| Bounded request body | `GATE_R1_006`–`008` | 4 MiB accepted; larger known- and genuinely unknown-length content rejected with controlled reason and zero sends. Copy is streamed to a capped destination, not read through an unbounded content stream buffer. This byte limit is not an input-token limit. |
| Serialized payload | `GATE_R1_009`–`015`, existing gate suite | Recursive duplicate properties, malformed JSON, unknown properties, model/tier/reasoning/output limit, streaming mismatch, unsupported image/audio/hosted tools, and multiple-completion `n` are rejected. Exact outgoing URI, method, Host, content headers, and bytes are observed by a synthetic terminal handler. |
| Snapshot / TOCTOU | `GATE_R1_Extra_RequestMutationAfterSnapshotCannotChangeForwardedEnvelope` | URI, Host, and content type are mutated during serialization after snapshot; only the validated original snapshot and payload are forwarded. The outgoing message is an isolated clone inaccessible to caller mutation. |
| Atomic authorization | `GATE_R1_023`–`027`, expiration-at-consumption test | Nested restoration, revocation on out-of-order disposal, consumed child inheritance, scope-level same-ID recreation, expiry and at-most-one HTTP send are deterministic. Context consumption is compare/exchange-based; gate consumption occurs after full validation and immediately before forwarding. |
| Application configuration bypass | `GATE_R1_018`–`022` | Actual application registration rejects a host-supplied non-null Transport and alternate Endpoint, accepts canonical Endpoint, and produces a raw SDK client path that is rejected without authorization when using the configured gated transport. SDK getters default to null for Endpoint and Transport in the installed version. |
| Service discovery | `GATE_R1_021`–`022`, existing four-keyed-client tests | Native `OpenAI.Chat.ChatClient` is not directly registered or discoverable via application `IChatClient`; validator/options policy services are not exposed through `GetService`. All four keyed clients still resolve as usage-tracked clients. |
| Streaming | `GATE_R1_031`–`035` | One authorization is issued for the initial SDK request. Consumption occurs before the first yielded update; caller observes Current as null between updates and advancement does not issue another authorization. Early disposal, cancellation, gate rejection and failing usage-record persistence retain expected status/primary exception. Synthetic terminal sends remain one. |
| Usage correlation | `GATE_R1_028`–`035` | Request, execution and assignment IDs match; agent/provider/model/tier/streaming/status/error fields are checked. Gate rejections preserve null token counts. Early disposal without usage also leaves counts unknown. |
| Production redirect settings | `GATE_R1_036` | Actual production registration resolves `SocketsHttpHandler` with `AllowAutoRedirect=false`, `UseCookies=false`, and `UseProxy=false`; no connection is initiated. |
| Synthetic redirect behavior | `GATE_R1_037` | SDK receives a synthetic 302 with an external `Location`, surfaces `ClientResultException`, and invokes the terminal handler exactly once. This test proves neither the runtime behavior of SocketsHttpHandler nor network isolation. |

## Authorization lifecycle semantics

Authorization is atomic and single-use per state/scope. Expiration is rechecked after the atomic claim; expired state does not become consumable. Scope disposal revokes the state even when async children inherited the same state reference. Normal nested disposal restores the parent; out-of-order disposal cannot reactivate a revoked parent.

A trusted in-process caller may create a new scope with a previously used RequestId. `GATE_R1_026` explicitly demonstrates this approved limitation. Normal application issuance generates a fresh request ID. There is no unbounded used-ID table, persistence, or durable replay protection.

## Supplementary read-only review

A bounded read-only security pass found no vulnerabilities in the reviewed configured transport and lifecycle changes. It did not assess independently constructed clients or establish process-wide isolation, and it is not the separate independent evaluation required before formal closure.

## Trust-boundary limitations

The gate protects the configured application transport path only. It does not constrain arbitrary code that creates a separate SDK client/transport, mutates trusted DI registrations, uses reflection, accesses process credentials, or establishes a direct network connection. Authorization issuance is trusted in-process and unauthenticated. Function-tool execution authorization is not provided.

The body-size bound does not establish a token bound. There is no complete billing guarantee, monetary budget reservation, persistent financial enforcement, durable replay prevention, or execution-wide model-request limit.

## Redirect classification

`GATE_R1_036` is configuration inspection. `GATE_R1_037` uses an entirely synthetic terminal handler and demonstrates the installed SDK's surfaced exception and absence of a second invocation in that test chain. Neither evidence item sends a real request or independently validates SocketsHttpHandler's redirect implementation.
