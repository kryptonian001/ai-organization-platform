# FIN-BOUND-002C — Independent Deficiency Disposition

## Summary

| Original ID | Disposition | Closure status |
|---|---|---|
| F002C-01 | Closed | Specific rejection evidence and zero-send checks are present. |
| F002C-02 | Partially remediated | One confirmed unsupported `tool_choice` validation gap remains; blocks closure. |
| F002C-03 | Closed within configured application composition | No process-wide isolation claim. |
| F002C-04 | Closed within documented scope-level semantics | Same-ID new-scope recreation remains a documented limitation. |
| F002C-05 | Closed | Correlation and streaming lifecycle verified with synthetic application traffic. |
| F002C-06 | Closed with bounded redirect evidence | Configuration and synthetic response behavior only. |
| F002C-07 | Reconciled with documented limitation | 391-name current baseline independently reconciled; historical 354 run not reproduced. |

## F002C-02-R1 — `tool_choice` is not validated

- **Severity:** Medium (acceptance/security-policy gap)
- **Confidence:** 9/10
- **Source:** `src/AI.OpenAI/Transport/OpenAIRequestValidator.cs:20-23, 169-172, 269-296`
- **Status:** Open; closure-blocking within the approved serialized-request acceptance criteria.

### Evidence

The root allowlist expressly accepts `tool_choice` at lines 20-23. `ValidatePayload` calls `ValidateTools` at lines 169-172. `ValidateTools` returns when `tools` is absent and, when present, validates only each item in the `tools` array (lines 269-296); it never reads or validates the `tool_choice` property. Therefore an otherwise valid payload may include a `tool_choice` object containing an unsupported/hosted-tool discriminator or arbitrary shape and still pass this gate. This is a source-level determination; no request was sent to a live provider.

### Preconditions and impact

A caller reaches the normal authorized application path and supplies chat options/request data that serialize to a valid request with a `tool_choice` value not supported by this application policy. The mandatory authorization, endpoint and transport checks still apply. The gate can nevertheless forward that unvalidated choice to the configured terminal handler. The evidence does not establish that the provider accepts the malformed or mismatched choice or executes a hosted tool; it does establish that the gate does not enforce the claimed unsupported-feature rejection on this field. This weakens the deterministic request policy and could cause unintended provider-side request handling or an avoidable provider rejection.

### Existing test coverage

`GATE_R1_012_HostedToolIsRejected` in `tests/AgentEvaluationTests/Security/OpenAIRequestGateRemediationTests.cs:153-159` rejects a hosted tool declared in the `tools` array. Existing tests assert zero sends for that case. No test supplies a hosted/unknown `tool_choice`, checks the exact controlled rejection reason, and proves zero sends. Existing tests therefore do not close this path.

### Recommendation

Validate `tool_choice` against the approved request forms and ensure it is consistent with the validated function-tool definitions. Reject unsupported/hosted discriminators and unknown nested properties with `ProviderRequestRejectedException` before authorization is consumed or any terminal send occurs. Add deterministic synthetic cases for unsupported choice type, unknown shape and allowed function choice; assert the controlled reason, zero terminal sends and the authorization/usage outcome.

## Other acceptance dispositions

### F002C-01 — Closed

`GATE_COMP_001` and `GATE_COMP_003` inspect the exception chain for `ProviderRequestRejectedException`, assert `Missing or unavailable request authorization.`, and assert zero terminal-handler sends (`tests/AgentEvaluationTests/Usage/ProcessingTierCompositionIntegrationTests.cs:391-415, 430-460`). An unrelated exception cannot satisfy the explicit rejection-type/reason assertions.

### F002C-03 — Closed within configured application composition

`OpenAIServiceCollectionExtensions` constructs the required gated transport and rejects host transport replacement or alternate endpoint (`src/AI.OpenAI/OpenAIServiceCollectionExtensions.cs:77-105`). Actual DI tests cover replacement, canonical/alternate endpoints, raw SDK use through the configured transport, direct native SDK registration, and policy service discovery (`ProcessingTierCompositionIntegrationTests.cs:463-586`). `Program.cs` registers CTO, SRE, SoftwareEngineer and QAEngineer through `UsageTrackingChatClient` (`src/Agents.WebAPI/Program.cs:29-75`); role tests exercise all four. Independently constructed clients, arbitrary host mutation, credentials and network stack are outside this configured-path result.

### F002C-04 — Closed within documented scope semantics

`ProviderRequestAuthorizationContext` uses `AsyncLocal`, atomic compare/exchange consumption, a consumption-time expiry recheck, and scope-local revocation (`src/Agents.Runtime/Context/ProviderRequestAuthorizationContext.cs:20-35, 38-72, 75-104`). Existing and R1 tests cover independent contexts, inherited revocation, concurrent use, nested restoration, out-of-order disposal, inherited consumed state and expiration (`ProviderRequestAuthorizationTests.cs:29-174`; `ProviderRequestAuthorizationRemediationTests.cs:9-109`; `OpenAIRequestGateRemediationTests.cs:254-300`). `GATE_R1_026` explicitly demonstrates that a trusted caller can create a new scope with a previously used RequestId. This is not global or durable replay protection and is documented, not a defect within the approved semantics.

### F002C-05 — Closed

Application composition tests match authorization request ID, execution ID, assignment ID and usage records; assert failed rejection records with null token counts; verify exactly one streaming issuance/consumption, no current authorization between updates, incomplete early-disposal status, cancellation status and primary exception preservation (`ProcessingTierCompositionIntegrationTests.cs:589-819`). The recording test context delegates `BeginScope` and `TryConsume` to the real `ProviderRequestAuthorizationContext` (`:880-915`); instrumentation does not replace the production atomic mechanism. Existing four-role tests preserve tracked usage. Structured output, function-calling and sequential workflow regressions remain in the full passing suite.

### F002C-06 — Closed with bounded evidence

The production registration resolves `SocketsHttpHandler` with `AllowAutoRedirect=false`, `UseCookies=false`, and `UseProxy=false` (`OpenAIServiceCollectionExtensions.cs:52-58`); `GATE_R1_036` inspects those exact resolved values. `GATE_R1_037` supplies a synthetic redirect response and observes one terminal invocation and no follow-up (`ProcessingTierCompositionIntegrationTests.cs:822-860`). This is not physical socket testing or proof of network isolation.

### F002C-07 — Reconciled with documented limitation

Independent comparison of the pre-R1 391-name log to the current detailed execution log found 391 retained names, 0 missing, and 43 additions. The historical architecture-test rename is `ProviderRegistrationUsesInjectedTransportAndEnforcesTier` → `ProviderRegistrationUsesInjectedTerminalHandlerAndEnforcesTier`; current assertions still verify synthetic response text, request/tier properties, and absence of an unkeyed application `IChatClient` (`tests/AgentEvaluationTests/Architecture/ProviderCompositionArchitectureTests.cs:51-97`). The historical 354-execution artifact was not independently reproduced or used as current evidence.

## Additional evidence limitations (not separate confirmed vulnerabilities)

- Cancellation is propagated through `CopyToAsync`, checked before consumption and not caught broadly; unrelated serialization exceptions are not caught by the gate (`OpenAIRequestGateHandler.cs:87-124, 126-142`). Existing cancellation tests cover request cancellation, but no dedicated test injects an unrelated serialization exception and asserts identity preservation. This is verified by control-flow inspection, not a dedicated regression test.
- `OpenAITransportFactory` owns an `HttpClient` constructed with the gate as its handler; that handler owns its terminal inner handler (`OpenAITransportFactory.cs:10-23, 31-34`; `OpenAIRequestGateHandler.cs:19-27`). The default terminal handler is also created as a DI singleton. No security bypass was identified, but disposal ownership overlap and non-idempotent custom-handler behavior are not directly tested.
- The 4 MiB bound limits serialized bytes, not tokens. No excluded financial, durable replay, process-wide isolation, or function-tool-authorization capability is claimed.