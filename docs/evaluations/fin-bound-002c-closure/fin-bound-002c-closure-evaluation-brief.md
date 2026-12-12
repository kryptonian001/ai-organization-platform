# FIN-BOUND-002C Independent Closure Evaluation Brief

## Decision

**Determination: Partial. Formal closure eligibility: No.** One confirmed request-policy gap remains in F002C-02. The configured OpenAI application path is gated, but the payload validator allows the `tool_choice` root property without validating its shape or discriminator. Existing hosted-tool test coverage rejects a hosted tool declared under `tools`, not a hosted/unsupported `tool_choice`. See `src/AI.OpenAI/Transport/OpenAIRequestValidator.cs:20-23,169-172,269-296` and `identified-deficiencies.md`.

This finding establishes that the gate can forward an unsupported/unvalidated choice on an otherwise authorized request. It does not establish provider acceptance, hosted execution, or an authorization/endpoint/transport bypass. A deterministic test and validation before terminal send are required to satisfy the approved serialized-request criteria.

## Independently reproduced evidence

- Branch `feature/fin-bound-002c`, HEAD `1baf80bdda3be595698cfdccef4c9e3a7eb8e481`; worktree was already dirty. Its pre-evaluation state and diffs are captured in `initial-state.log`. Existing developer changes were preserved.
- Restore succeeded. Full solution build succeeded with 0 warnings and 0 errors.
- MTP discovery output contains 426 entries. The execution output contains 434 named cases: 434 passed, 0 failed, 0 skipped. One generic data-driven delegation entry expands into nine named results, giving the eight-case difference.
- The current exact-name set equals the R1 final set: 391/391 pre-remediation names retained, 43 additions, none missing. The historical rename from `ProviderRegistrationUsesInjectedTransportAndEnforcesTier` to `ProviderRegistrationUsesInjectedTerminalHandlerAndEnforcesTier` preserves synthetic response, request/tier and application-registration assertions. The historical 354-run was not independently reproduced.
- Resolved target is .NET 10. Resolved dependencies: Microsoft Agent Framework 1.28.0; OpenAI 2.14.0; Microsoft.Extensions.AI.OpenAI 10.11.0; Microsoft.Extensions.AI.Abstractions 11.0.1; System.ClientModel 1.15.0 in production and test graphs. R1 introduced no package/version changes; the observed project-file diff is formatting-only.
- No live provider request or attempt occurred; API expenditure was $0.00. Application tests used synthetic terminal handlers or rejecting guards; standalone SDK compatibility tests remained independently synthetic.

## Original deficiency disposition

- **F002C-01: Closed.** Specific rejection type/reason and zero downstream sends are asserted.
- **F002C-02: Partially remediated.** Destination, method, Host, media type/encoding, exact 4 MiB boundary, unknown-length oversize, duplicate properties, content/tool definitions, streaming match, framing, length, snapshot identity and cancellation flow were checked. `tool_choice` remains unvalidated and closure-blocking. Unrelated serialization-exception preservation is supported by source flow but lacks a dedicated injected-exception regression test.
- **F002C-03: Closed within configured application composition.** Replaced transport and alternate endpoint fail, canonical endpoint uses gate, raw SDK on configured transport rejects without authorization, raw SDK is not directly registered/discoverable, and all four employee clients retain usage tracking. No process-wide isolation is claimed.
- **F002C-04: Closed within documented scope semantics.** Single-use atomic consumption, expiry, disposal, nesting, out-of-order disposal, inherited state and async isolation are tested. Trusted same-ID new-scope recreation remains allowed; no durable replay protection is claimed.
- **F002C-05: Closed.** Authorization/usage IDs and execution/assignment correlation, one stream authorization, inter-yield unavailability, failed usage with unknown tokens, early disposal, cancellation and primary exceptions are verified with synthetic composition and production authorization logic.
- **F002C-06: Closed with bounded evidence.** Production `SocketsHttpHandler` flags are read and verified; synthetic redirect yields one terminal invocation. Physical socket behavior was not tested.
- **F002C-07: Reconciled with documented limitation.** Current 391-name regression is independently verified. The unavailable historical 354 execution is not represented as reproduced.

## Architecture and restrictions

The evaluation is read-only except for the required evaluation artifacts in this directory. No production source, tests, configuration or dependencies were modified. No commit, push, merge, or GitHub issue change occurred. Read-only issue checks confirmed parent #19 and sub-issue #101 remain open; the human owner retains closure authority.

The task does not claim verified input-token bounds, complete billing, monetary reservations, persistent financial controls, durable replay prevention, process-wide network or credential isolation, authenticated authorization issuance, agent function-tool authorization, or execution-wide model request limits. The 4 MiB cap is a byte-size bound, not a token bound.

## Review handoff

Before closure, remediate or explicitly resolve the `tool_choice` acceptance gap by validating supported choice forms and adding zero-send synthetic tests. Preserve this evaluation and the limitation concerning the historical 354-run. Detailed evidence is in `evaluation-report.md`, `identified-deficiencies.md`, `evaluation-results.json`, `transport-security-assessment.md`, `named-regression-reconciliation.txt`, and the saved logs.