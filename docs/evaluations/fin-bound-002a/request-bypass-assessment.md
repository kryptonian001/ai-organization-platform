# FIN-BOUND-002A — Request mutation and bypass assessment

**Assessment date:** 2026-12-10. No production files or tests were changed.

## Current mediated path and known gaps

The normal keyed path is `UsageTrackingChatClient -> OpenAIProcessingTierChatClient -> M.E.AI OpenAI adapter -> OpenAI.Chat.ChatClient -> System.ClientModel -> HTTP transport` (`src/Agents.WebAPI/Program.cs:47-67`). The tier middleware clones `ChatOptions`; rejects caller ModelId that differs from the configured model and rejects a caller-supplied `RawRepresentationFactory`; then sets the approved model and installs its own native-options factory (`src/AI.OpenAI/OpenAIProcessingTierChatClient.cs:90-119`). The native factory fixes `service_tier=default` and a JSON patch `reasoning_effort=none` (`:125-138`).

This protects normal `IChatClient` callers from the two expressly checked mutations, but it does not yet enforce a cost-bounded request:

| Mutation / route | Present behavior and risk |
|---|---|
| Model | Mismatched `ChatOptions.ModelId` is rejected; absent value is set to configured model. This is verified in code/tests. Native SDK/raw body paths can bypass this wrapper. |
| Requested processing tier | Host `OpenAIRuntimeSettings` accepts only Standard (`OpenAIRuntimeSettings.cs:39-49`); native options set Default. Normal `ChatOptions` has no typed service-tier property. Raw SDK/pipeline access can choose `ServiceTier`; endpoint/account configuration can change via host-owned `OpenAIClientOptions`. |
| Output maximum | `ChatOptions.MaxOutputTokens` is not overwritten or capped. Adapter maps it only when native `MaxOutputTokenCount` is null. Caller may raise it or omit it; no application cap currently exists. Synthetic probe confirms value 17 is serialized. |
| Raw native options | Caller-provided `RawRepresentationFactory` is rejected on this wrapper. This does not prevent bypass through the underlying native SDK, `IChatClient.GetService`, or pipeline policies. |
| `AdditionalProperties` | Generic dictionary is cloned as a collection, but values are shallow/shared. The adapter's known mappings include strict structured function schemas and image `detail`; unknown arbitrary keys are not a general native-options transport. Do not equate this with safety: nested content, supported mappings, and raw SDK service access still need inspection. |
| Functions/tools | Caller `ChatOptions.Tools` is passed to the adapter. Function schemas and tool definitions enter the serialized prompt. The adapter also recognizes `HostedWebSearchTool` and sets native web-search options. No host allow-list or schema-size/call-count restriction exists in tier middleware. Hosted/provider tools can add fixed/per-call charges. |
| Structured output | `ResponseFormat` is mapped to native response format/schema. Existing tier middleware does not remove or size-limit it. The caller format does not alter output cap by itself; it may add input tokens. |
| Modalities/raw messages | Adapter accepts raw native `OpenAI.Chat.ChatMessage`, raw `ChatMessageContentPart`, image, audio, PDF, and hosted-file content paths. Current tier middleware does not reject them. Some are unsupported or unpriced for the configured model. |
| Provider-managed state | `ChatOptions` includes ConversationId, continuation/background fields. The current Chat Completions adapter path does not intentionally enable these, but no explicit rejection exists. Other/alternate provider paths must not silently add state or background polling. |
| Client construction / transport | `OpenAIClientOptions` is a replaceable DI singleton (`OpenAIServiceCollectionExtensions.cs:38-40`) and exposes Endpoint, Transport, RetryPolicy. Host/test code can replace it. The host must own and freeze the production configuration; an agent must never select it. |
| Mutation between checking and send | `ChatOptions.Clone()` copies scalar caps, but shallow-copies collection elements. The middleware passes the original message enumerable through; it does not materialize/freeze it. Lazy enumeration or shared message/tool/schema objects can change after an upstream validation. |

## Custom delegation and workflow coverage

`Organization.Application.Services.DelegationService` creates a usage execution scope, resolves keyed AIAgents, calls CTO once to build a plan, then executes up to five assignments sequentially and calls CTO again for the final assessment (`src/Organization.Application/Services/DelegationService.cs:19-20,48-96,165-171,238-305,348-394`). This is at most seven high-level `AIAgent.RunAsync` calls, not seven model requests: each ChatClientAgent may make multiple `IChatClient` calls during function/tool invocation. `DelegationUsageIntegrationTests.USG_018_DelegationUsageIsCorrelated` observes three calls for CTO plan, one SRE assignment and CTO assessment (`tests/AgentEvaluationTests/Usage/DelegationUsageIntegrationTests.cs:13-68`). The production agents resolve the same keyed clients, so the proposed middleware covers these normal model invocations. The current usage execution scope only correlates usage; it does not cap model calls or attempts.

The sequential workflow similarly resolves the same four keyed agents (`IncidentInvestigationWorkflow.cs:11-31`); its synthetic integration test observes four calls (`ProcessingTierCompositionIntegrationTests.cs:133-145`). These application-level paths do not defeat a shared IChatClient wrapper, but custom code resolving native SDK services can, so a common final transport remains necessary.

## Direct native and adapter policy bypasses

The exact-version adapter source v10.11.0 implements `IChatClient.GetService` and returns the underlying `OpenAI.Chat.ChatClient` and `OpenAIRequestPolicies` when requested. Reflection against installed `Microsoft.Extensions.AI.OpenAI` 10.11.0 confirms `OpenAIRequestPolicies.AddPolicy(PipelinePolicy, PipelinePosition)`. The SDK exposes a lower-level public `ChatClient.CompleteChatAsync(BinaryContent, RequestOptions)` overload. An application component that can obtain these services can bypass `OpenAIProcessingTierChatClient` and submit native/raw requests or add policies which mutate them.

Additionally, `OpenAIProcessingTierChatClient` is registered by concrete keyed type in `OpenAIServiceCollectionExtensions.cs:45-60`; application code can resolve it. `IChatClient.GetService` is a service-discovery extension path through delegating clients. The absence of an unkeyed raw client is useful but does not prove complete mediation. The adapter's own policy surface and raw ChatClient are reachable unless explicitly denied/encapsulated.

## Keep inspection and transmission bound to the same request

An `IChatClient` preflight is needed to evaluate a policy before the SDK call, but alone is not a complete enforcement boundary: it runs before M.E.AI translates messages/options, before native request policies, and before JSON serialization. Materialize input and clone/freeze scalar and collection state at the outer boundary; then use exactly that snapshot downstream. Do not calculate from a mutable/lazy `IEnumerable<ChatMessage>` and later re-enumerate the caller's object graph.

The final gate must be after adapter/SDK serialization and any permitted request policies, immediately before network I/O. It must:

1. Parse/validate method, endpoint, model, `service_tier`, `max_completion_tokens`, reasoning setting, tools, response format, modalities, state flags, and allowed fields from the actual outbound body.
2. Compare the body to the host-approved snapshot/fingerprint and enforce its input/output/feature limits.
3. Forward the same buffered bytes it validated, not reserialize a different mutable object.
4. Count every final transport send, prevent automatic redirects/retries, and account for cancellation/lost-response attempts conservatively.
5. Be the only transport used by all SDK clients, including direct native clients and adapter pipelines.

This is why the recommended architecture combines **provider-independent IChatClient admission middleware** with a **provider-specific final HTTP/transport gate**. The first performs policy lookup and fail-closed cost evaluation; the second supplies complete mediation for every serialized model request. The transport must itself be protected from replacement by untrusted request/agent input.

## Feature allow-list recommendation

Initial supported request shape should be deliberately narrow: configured `gpt-6-luna`, Chat Completions only, `service_tier=default`, fixed `reasoning_effort=none`, positive host-derived `max_completion_tokens <= 128000`, text-only fully materialized messages, no conversation/continuation/background state, no raw representations, and only bounded host-approved local function tools/schemas. Reject HostedWebSearchTool and all provider-hosted tools; reject images/audio/files and any unrecognized/experimental native request field. Structured output can be allowed only after its full schema is frozen, included in the trusted input-bound method, and passed unchanged to transport.

## Evidence classification

- **Verified against installed SDK/adapter:** option APIs; adapter service discovery and `OpenAIRequestPolicies` public `AddPolicy`; SDK raw-body overload; `ChatOptions.Clone()` semantics; existing model/raw-factory guards.
- **Verified through synthetic transport:** effective serialized model/output/service-tier/reasoning JSON for the current pipeline; raw requested output count passes through. Probe is not provider-side evidence.
- **Documented provider behavior:** GPT-6 Luna endpoint/features and tool/pricing documentation.
- **Inferred:** native `GetService`/pipeline access can bypass an IChatClient-only check; final serialized HTTP gate catches those paths when every client shares the same protected transport.
- **Unsupported today:** complete mediation, immutable request snapshot, input modality/tool restriction, final request-body policy, transport attempt gate.
- **Unverified:** default production redirect behavior and account/endpoint-level feature configuration.

## References

- Current tier middleware: `src/AI.OpenAI/OpenAIProcessingTierChatClient.cs:90-138`.
- Provider registration: `src/AI.OpenAI/OpenAIServiceCollectionExtensions.cs:29-60`.
- App composition: `src/Agents.WebAPI/Program.cs:27-67`.
- Adapter exact-version source: https://github.com/dotnet/extensions/blob/v10.11.0/src/Libraries/Microsoft.Extensions.AI.OpenAI/OpenAIChatClient.cs (checked 2026-12-10).
- ChatOptions exact-version source: https://github.com/dotnet/extensions/blob/v11.0.1/src/Libraries/Microsoft.Extensions.AI.Abstractions/ChatCompletion/ChatOptions.cs (checked 2026-12-10).
