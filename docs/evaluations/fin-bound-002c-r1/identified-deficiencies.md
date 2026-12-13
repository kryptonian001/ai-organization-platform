# FIN-BOUND-002C-R1 Identified Deficiencies

## Status summary

All scoped F002C-01 through F002C-06 deficiencies have deterministic evidence and are marked remediated within the configured application boundary. F002C-07 is reconciled with the historical artifact limitation stated explicitly. No new in-scope blocker remains. This is an implementation report, not formal issue closure.

| ID | Status | Evidence / resolution |
|---|---|---|
| F002C-01 | Remediated | `GATE_COMP_001` and `GATE_COMP_003` now locate the actual `ProviderRequestRejectedException` in the SDK exception chain, assert `Missing or unavailable request authorization.`, and assert zero terminal-handler sends. They can no longer pass on unrelated setup or serialization failures. |
| F002C-02 | Remediated | `GATE_R1_001`–`017` cover canonical/foreign/port Host values, media type and encoding, 4 MiB boundary, unknown-length oversized content, nested duplicate JSON, image/audio and hosted-tool rejection, stream mismatch, unknown root properties, exact envelope/payload, fragments, and user information. Additional tests cover post-snapshot mutation, conflicting transfer framing, and mismatched Content-Length. Rejections assert the controlled reason and zero sends. |
| F002C-03 | Remediated within the configured application path | `GATE_R1_018`–`022` exercise actual WebApplicationFactory application registrations, replacement transport and alternate endpoint rejection, canonical endpoint acceptance, raw SDK use of the configured gate without authorization, SDK defaults, and native client/policy service discovery. All four keyed employee clients retain the usage-tracked chain. No arbitrary independent SDK-client or process isolation claim is made. |
| F002C-04 | Remediated for scope-level single-use semantics | `GATE_R1_023`–`027` cover nested restore, out-of-order disposal, inherited consumed authorization, same-ID scope recreation, and synchronized concurrent HTTP requests. Additional expiration-at-consumption evidence verifies failed consumption revokes the state. No global replay ledger is introduced. |
| F002C-05 | Remediated | `GATE_R1_028`–`035` verify request/execution/assignment correlation, metadata, one usage row, gate rejection as failed with unknown token counts, single streaming issuance, authorization unavailable between updates, early disposal/incomplete usage, cancellation classification, and primary rejection preservation even when the test recorder throws. |
| F002C-06 | Remediated with bounded claim | `GATE_R1_036` inspects actual production `SocketsHttpHandler` values (`AllowAutoRedirect`, `UseCookies`, `UseProxy` all false) without sending. `GATE_R1_037` confirms the SDK treats the synthetic 302 as `ClientResultException` and only one synthetic terminal invocation occurs. This does not claim that a synthetic handler proves SocketsHttpHandler runtime behavior. |
| F002C-07 | Reconciled | Exact R1 named comparison: 391/391 pre-edit names retained; 43 additions; no missing, failed, skipped, or R1-renamed execution. Prior architecture-test rename and retained assertions are documented in the remediation report. The original 354-execution run artifact was unavailable; no fresh historical reproduction is claimed. |

## Newly discovered / fixed during remediation

1. The first request-envelope framing check called `request.Headers.Contains("Content-Length")`, which throws `InvalidOperationException` because Content-Length belongs to `HttpContentHeaders`. This was removed; declared content length is parsed and matched to the serialized byte count, while transfer-encoding and trailer framing remain rejected. The new exact-reason tests exposed and verify the correction.
2. `ReadAsStreamAsync` can create an internal full-body buffer for custom `HttpContent`, undermining a bounded outer copy. Buffering now uses `HttpContent.CopyToAsync` into a capped destination stream, which rejects on the first write that would exceed 4 MiB. Both known and genuinely unknown-length content are tested.
3. Expiration can occur after an authorization is read but before its consumption is accepted. `TryConsume` now claims atomically and rechecks expiry before returning success; a failed expired claim is revoked.
4. The multiple-completions scenario is rejected as unsupported root property `n`; this is the current controlled policy reason, and an independent `synthetic_unknown` property test ensures the unknown-property criterion does not depend on that case.

## Approved limitations / remaining risks

- Scope-level authorization is atomic and single-use only within its authorization state. A trusted caller can issue a fresh scope with an already used RequestId; this is intentionally documented and tested. There is no durable replay prevention.
- Authorization issuance remains trusted in-process; authenticated issuer boundaries are not established.
- The payload byte cap is not a token-count bound. Billing completeness, atomic monetary reservation, persistent financial enforcement, and execution-wide request limits remain out of scope.
- The configured gate does not isolate arbitrary code that constructs an independent SDK client, changes trusted DI registration, uses reflection/process credentials, or bypasses process network controls.
- Agent function-tool authorization is not implemented.
- Production redirect configuration is inspected without network use. The synthetic redirect test checks SDK handling and call count only.
- The original historical 354-test execution artifact remains unavailable for independent reproduction.
