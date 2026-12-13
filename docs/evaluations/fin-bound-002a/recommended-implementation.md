# FIN-BOUND-002A — Recommended FIN-BOUND-002 implementation

**Status:** Design only. Do not implement from this evaluation while input-token and billing evidence remain blocked.

## Smallest viable architecture

Use existing `RequestCostBoundCalculator` as pure arithmetic, not as the admission decision or spending authorization. Add one application-owned policy snapshot/admission service, one provider-independent `IChatClient` admission middleware, and one OpenAI-specific final outbound request gate. Keep the existing provider boundary and avoid SQL Server, EF Core, distributed services, cryptographic infrastructure, or package upgrades for this local-first prototype.

### Proposed files

| Path | Purpose |
|---|---|
| `src/Organization.Application/Interfaces/Financial/IRequestCostBoundPolicyProvider.cs` | Resolve a host-approved immutable policy by provider/model/requested tier/time; never accept an agent-supplied policy. |
| `src/Organization.Application/Interfaces/Financial/IRequestInputTokenBounder.cs` | Obtain a verified upper bound for a frozen request or return an explicit unsupported/unverified result. Do not ship an approximate tokenizer implementation as verified. |
| `src/Organization.Application/Services/Financial/RequestCostBoundAdmissionService.cs` | Resolve the snapshot, validate scope/effectivity/coverage/limits, call `IRequestCostBoundCalculator`, return a bounded admission record or fail closed. No spending authorization implied. |
| `src/Agents.Runtime/Context/RequestBoundExecutionContext.cs` | Carry host-created execution ID and atomic maximum model-call/transport-attempt budget across tool loops and sequential workflows. This must be distinct from usage-accounting context. |
| `src/Agents.Runtime/Middleware/RequestCostBoundChatClient.cs` | Materialize/freeze messages and options; reject unsupported modes; run policy + preflight for each model invocation; force host-controlled output maximum; guard each invocation/stream. |
| `src/AI.OpenAI/Transport/OpenAIRequestGateHandler.cs` | Validate the actual serialized Chat Completions request, correlate it to the admitted immutable snapshot, enforce provider-specific fields and attempt count, then forward the identical buffered body. |
| `src/AI.OpenAI/OpenAIServiceCollectionExtensions.cs` | Compose a host-owned no-retry, redirect-disabled transport; keep its options/pipeline inaccessible to request/agent code. |
| `src/Agents.WebAPI/Configuration/RequestCostBoundPolicySettings.cs` | Parse separate accounting-bound policy configuration, dates, policy ID and human approval reference; do not merge with `Financial:Pricing`. |
| `src/Agents.WebAPI/Program.cs` | Register immutable policy provider/admission service, attempt context and final client chain for all four keyed roles. |
| `src/AI.OpenAI/OpenAIProcessingTierChatClient.cs` | Preserve current model/tier/`RawRepresentationFactory` guards; constrain allowed provider options and ensure a host-selected output cap reaches native `MaxOutputTokenCount`. |
| `tests/AgentEvaluationTests/Financial` and `tests/AgentEvaluationTests/Usage` | Deterministic admission, transport, wiring, function-loop, workflow, stream and bypass regression tests; reuse the existing synthetic transport. |

These are proposals, not existing files. The input estimator implementation remains blocked until its evidence is verified.

## Provider-independent APIs

`IRequestCostBoundPolicyProvider` should return an immutable `RequestCostBoundPolicySnapshot` identified by policy GUID, approval reference, effective-from, expiry, provider/model/tier, max supported limits and complete maximum rates/charges. `IRequestInputTokenBounder` should return a verified numeric maximum plus evidence/reference and fail explicitly if it cannot bound the exact frozen request. `RequestCostBoundAdmissionService` owns sequencing and returns the calculator result with an admission decision; it must not return success on a missing dependency or incomplete coverage.

Do not accept `RequestCostBoundPolicy`, verification booleans, max tokens, attempt counts, pricing, policy IDs, model, or tier from agent/user request payloads. Treat the calculator input as host-generated. The current calculator is intentionally pure and has no authentication of its `ApprovalReference` (`FIN-BOUND-001 evaluation-report.md:95-103,192-211`).

## Provider-specific controls

`OpenAIRequestGateHandler` is required because the M.E.AI adapter exposes the native `ChatClient` and `OpenAIRequestPolicies` through `GetService`; an IChatClient wrapper alone is bypassable. The provider-specific gate must see final serialized JSON after all adapter translation/pipeline policies. It should reject any non-allow-listed endpoint/field, mismatched model, non-default tier, changed output count/reasoning setting, unsupported modality/state/tool, missing admission fingerprint, and request whose bytes differ from the frozen canonical snapshot. Validate then forward those same bytes.

Configure the singleton OpenAI client with `RetryPolicy = new ClientRetryPolicy(0)` and an HTTP handler configured with automatic redirects disabled. The gate consumes one budget unit for every transport send before network handoff; network errors, timeout, cancellation after send, or abandoned stream do not refund. Ensure no additional transport/proxy handler retries. The M.E.AI adapter remains the normal serialization path.

## DI and middleware order

For each role:

```text
ChatClientAgent / workflow agent
  -> UsageTrackingChatClient
    -> RequestCostBoundChatClient
      -> OpenAIProcessingTierChatClient
        -> M.E.AI OpenAI adapter
          -> OpenAI SDK
            -> protected OpenAIRequestGateHandler / no-redirect transport
```

This order preserves usage tracking of rejected/failed calls while the admission client sees caller-provided messages/options before provider conversion. It runs once per `IChatClient` model invocation, including every framework tool-loop iteration. The OpenAI tier layer then canonicalizes model/tier/native options. The final gate proves that serialization did not diverge. Register the *same* approved singleton chain for CTO, SRE, SoftwareEngineer and QAEngineer; do not register an unguarded default `IChatClient` or expose raw `ChatClient`, adapter, or mutable request policies as services.

The existing `DelegationService` makes at most seven high-level agent runs (CTO plan + up to five employee assignments + CTO assessment), but each run may have multiple function-loop chat requests. Its `UsageExecutionContext.BeginScope` is correlation only, not a financial attempt cap. Ensure the new request-budget scope is established at `DelegationService.ExecuteAsync` and propagated to all nested agent calls; reject before any next model invocation once exhausted.

At logical agent/workflow start, create a host-owned request-budget scope. The stream middleware must defer call/attempt consumption until enumeration would send the request, and consume before network dispatch. Tool/function execution between model calls does not restore the request budget. Cancellation before dispatch consumes no transport attempt; cancellation/loss after dispatch remains counted as potentially billable.

## Admission and failure sequence

1. Host authorizes a logical execution separately and opens an execution-wide model-call budget. FIN-BOUND cost calculation does not authorize or reserve spending.
2. On every `IChatClient` call, eagerly materialize messages and take an immutable snapshot of all option scalars, instructions, tools/schemas, formats, content parts and raw-representation markers. Reject lazy/unrecognized or mutable provider-specific content.
3. Reject unsupported API, modality, provider-hosted tools, conversation/background state, caller model/tier/native settings, excessive instructions/tools/schema/history, or absent execution scope.
4. Resolve exactly one immutable, currently effective non-expired host policy; check approval identity/reference and model/tier. Startup fails on duplicate, invalid, expired or incomplete policy configuration.
5. Obtain verified max input tokens from an estimator that understands the exact supported request. If absent/unverified, refuse before the provider call. Force an output cap selected by policy, at most 128,000; never trust a caller cap as the policy limit.
6. Build host-authored `RequestCostBoundInput` with verified limits and attempt count; calculate. Any status other than `Bounded`, including `IncompleteBillingCoverage` or `UnverifiedLimits`, throws a specific admission exception before provider invocation.
7. Validate the final serialized native request at the HTTP gate against the approved snapshot and request ID, cap output tokens, count the attempt atomically, and forward identical bytes once.
8. Record usage separately. Never translate a bounded result or successful provider call into budget approval, invoice settlement or permission to spend.

Use explicit typed failures (`MissingPolicy`, `PolicyExpired`, `IncompleteBillingCoverage`, `InputLimitUnverified`, `OutputLimitUnverified`, `AttemptLimitExceeded`, `UnsupportedFeature`, `SerializedRequestMismatch`). No broad catches or success-shaped defaults. The existing usage wrapper can record failures; preserve the admission exception.

## Policy provenance for local prototype

Use application-controlled, separately named settings (or a small checked-in host policy object), immutable record snapshots, stable policy ID, owner/approver identifier and reference, exact provider/model/tier, effective start and expiry. Load and validate once at startup and do not support hot replacement/config reload. Give only the host configuration owner control; never flow policy fields through agent state, tool arguments, `ChatOptions.AdditionalProperties`, HTTP request bodies, or caller-selected service resolution. Keep approved post-use accounting pricing separate from request upper-bound rates. Require explicit human owner approval before declaring a bound policy active. Repository `VerifiedAt` values and nonblank `ApprovalReference` are not proof of verification/authenticity.

This local single-process trust model is adequate only for prototype deployment where the executable and deployment configuration are controlled. Future multi-tenant/distributed production needs authenticated policy administration, durable authorization/reservation and concurrent budget accounting; that is not a reason to add SQL/EF/crypto now.

## Required deterministic tests

- Unit tests for policy resolution/expiration/duplicate/invalid configuration, approval and model/tier matching, calculator statuses, `BillingCoverageVerified=false` fail-closed behavior, no caller policy injection, and explicit refusal when input estimator returns unknown.
- Native synthetic serialization assertions for exact `model`, `service_tier`, `reasoning_effort`, `max_completion_tokens`, allowed tools/schema and endpoint, in both streaming and nonstreaming. Prove caller cannot raise/omit output cap; prove clone/snapshot values.
- Mutation/bypass tests for mutable options/tools/messages, lazy enumerables, `RawRepresentationFactory`, message/content raw representations, `AdditionalProperties`, structured format, extra local/provider-hosted tools, native `GetService`, raw `BinaryContent` API and adapter policy access. All attempts must be stopped at the final gate.
- Retry tests for default rejection/no implicit SDK retry (0), configured call cap, network failure, redirects, handler retry prohibition, timeout/cancellation, and actual transport counts. Only synthetic HTTP responses.
- MAF direct agent, structured output, each model call in function invocation, sequential workflow, custom delegation and all four roles: verify every model request shares the guard and aggregate execution budget.
- Streaming lazy-start, first enumeration, cancellation before/after send, partial stream, abandoned stream/disposal failure, and no refund after a transport send.
- Rejection tests assert zero synthetic provider sends; assert final serialized body is exactly the validated snapshot. Keep `ExternalProviderRequestGuard` for test paths that must make no provider request.

## Dependencies and readiness

No additional package is needed to configure the installed retry policy, cap output tokens, reuse synthetic handlers, or add DI/middleware. No dependency upgrade is recommended. A compatible input-bound mechanism is the blocking dependency; the current OpenAI 2.14.0 SDK has no input-token-count operation, and the documented count endpoint targets Responses payloads, not the current Chat Completions representation. Do not introduce tokenizer packages as a proxy for verified limits.

FIN-BUDGET-001 has no corresponding artifact found in the repository. Treat budget authorization/reservation as a separate future contract: if FIN-BUDGET-001 is expected to authorize or reserve, FIN-BOUND-002 must consume that explicit result, but never implement a hidden assumption here. FIN-BOUND-001 supplies only the pure calculator and its status model; it correctly has no spending permission.

**Implementation readiness: blocked** until a reliable, verified input upper bound and complete approved billing coverage are available. Output cap and SDK retry controls can be implemented immediately, but do not grant request execution while the remaining admission requirements fail.
