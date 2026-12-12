# FIN-BOUND-002A — Identified deficiencies and blockers

**Date:** 2026-12-10. Findings concern readiness for FIN-BOUND-002; no remediation was implemented.

| ID | Severity | Deficiency / evidence | Impact |
|---|---|---|---|
| FBOUND-002A-01 | Blocking | No trusted input-token upper bound is available for actual Chat Completions requests. `RequestCostBoundInput.MaximumInputTokens` is nullable and calculator correctly rejects missing/unverified counts (`RequestCostBoundCalculator.cs:84-107`). Local tokenizer/model/rendering compatibility is unverified; Responses token-count API is not the current request format. | No conservative pre-execution input cost bound; all requests must fail closed until evidence exists. |
| FBOUND-002A-02 | Blocking | Billing coverage incomplete. Approved catalog expressly excludes cache writes, >272k long-context rates, regional premium, tool fees, tax/discount and other categories (`gpt-6-luna-pricing-approval.md:65-76`); checked-in entry flags additional reconciliation (`appsettings.json:18-25`). Current provider page adds higher cache-write/long-context/tier/region/private-inference/tool rates. | `BillingCoverageVerified` must remain false; calculator must return `IncompleteBillingCoverage`. |
| FBOUND-002A-03 | Blocking | No active `RequestCostBoundPolicy` or policy provider is configured; `Program.cs:121-123` registers only the calculator. Its `ApprovalReference` is a nonblank string and verification bool is caller-supplied data, not authenticated provenance. | No trusted policy input; cannot enable bound admission. |
| FBOUND-002A-04 | Blocking | Existing output cap is caller-controlled and optional. Tier middleware does not set `MaxOutputTokenCount` (`OpenAIProcessingTierChatClient.cs:125-138`); caller `MaxOutputTokens` passes through. | A success-shaped cost result would not limit actual generated tokens. |
| FBOUND-002A-05 | Blocking | SDK retries are enabled by default: synthetic HTTP 500 yielded four attempts (initial + three retries). App client registration does not configure retry policy (`OpenAIServiceCollectionExtensions.cs:38-40`). | `MaximumAttempts=1` is false today; retry replay can create multiple possibly billable executions. |
| FBOUND-002A-06 | Blocking | No execution-wide model-call ceiling or enforced attempt budget across MAF loops/workflows. Existing tests show two model requests for one function tool and four for the sequential four-agent workflow (`ProcessingTierCompositionIntegrationTests.cs:116-145`). | A per-IChatClient result does not bound total logical agent/workflow spend. |
| FBOUND-002A-07 | Blocking | IChatClient-only mediation is bypassable. Adapter exposes raw `ChatClient` and `OpenAIRequestPolicies` via `GetService`; raw ChatClient accepts `BinaryContent` requests; transport/options are replaceable. | Caller/native request paths can bypass model/tier/cap validation unless a final shared transport gate exists. |
| FBOUND-002A-08 | Blocking | Request is not frozen between validation and transmission. Middleware clones options shallowly and passes `IEnumerable<ChatMessage>` through. Raw native message/content and mutable option/tool/schema references can differ downstream. | Inspection may not be of the request ultimately sent. |
| FBOUND-002A-09 | Blocking | Unsupported provider-cost features are not filtered: HostedWebSearchTool/native tools, images, audio, PDF/hosted files, background or other provider state, oversized schema/history. | Potential unpriced tokens and fixed/variable tool fees may bypass the input rate calculation. |
| FBOUND-002A-10 | Evidence gap | Model input ceiling 922k is public, but billing behavior of oversized/rejected requests and whether all billable hidden overhead is included is not confirmed. | Cannot treat provider rejection ceiling as a complete billable-input policy. |
| FBOUND-002A-11 | Evidence gap | Default production redirect and other transport retry behavior was not verified. Synthetic handler does not follow redirects. | Need explicit redirect-disabled, no-retry transport plus transport-send tests to substantiate attempts. |
| FBOUND-002A-12 | External dependency status | No FIN-BUDGET-001 document/source was found in the repository search. FIN-BOUND-001 itself explicitly does not implement budgets or reservations (`docs/evaluations/fin-bound-001/evaluation-report.md:192-211`). | Treat budget approval/reservation as a separate dependency/authorization contract, not part of successful bound arithmetic. |

## Controls feasible immediately (not sufficient for go-live)

- Set output cap from host policy using installed `ChatOptions.MaxOutputTokens` / native `MaxOutputTokenCount`; verify non-streaming and streaming serialized request bodies.
- Configure `OpenAIClientOptions.RetryPolicy = new ClientRetryPolicy(0)` and a redirect-disabled final transport; synthetic transport can verify it.
- Freeze request data, reject unsupported modalities/tools/state, close raw SDK/service-discovery exposure, and add an actual outbound request gate.
- Add separate immutable host policy snapshot/provenance and fail-closed DI/startup validation.

These controls do not establish complete billing coverage or a conservative input bound. Keep live provider execution unauthorized and API spend at $0.00 until blockers FBOUND-002A-01 through -09 and relevant evidence gaps are resolved.
