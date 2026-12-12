# FIN-BOUND-002A — Provider Request Enforcement Compatibility Assessment

**Evaluation date / evidence verification:** 2026-12-10  
**Branch:** `feature/fin-bound-002`  
**Commit:** `f0250491a3afee7ef4457aa3073949bd88319872`  
**Final determination:** **FIN-BOUND-002 is not ready for implementation as an enforceable pre-execution cost bound.** Several enforcement controls are available immediately, but there is no verified billable-input maximum and the approved billing profile is incomplete. Do not make provider calls or incur expense.

## Executive determination

| Question | Determination |
|---|---|
| Conservative input bound achievable now? | **No.** 922,000 maximum input is documented for accepted model requests, but is not an actual preflight count and does not establish billing for over-limit/rejected attempts. Tokenizer/model/format overhead and count-endpoint equivalence are unverified. |
| Output limits enforceable? | **SDK request serialization: yes. Provider-side enforcement: documented, not live-verified.** Both abstraction and native options have nullable int properties; the adapter maps it to `max_completion_tokens`. Current app does not set a host cap, so caller can choose/omit it today. |
| Provider attempts bounded today? | **No.** Default SDK policy allows initial + 3 retries; synthetic HTTP test measured four sends. No workflow-wide cap or explicit redirect-disabled transport is composed. |
| Complete billing coverage? | **No.** Approved pricing is estimated short-context token accounting; explicitly excludes multiple charges. Keep `BillingCoverageVerified=false`. |
| All model requests intercepted today? | **No.** Normal four keyed agent paths share middleware, but raw adapter/native SDK, `GetService`, custom policy and replaceable transport paths can bypass an IChatClient-only gate. |
| Additional dependency required? | **No package upgrade is required for output cap or retry configuration.** Input token limit evidence/mechanism is unresolved; existing SDK 2.14.0 has no input-token-count operation. No new tokenizer is recommended without exact model compatibility. |
| External provider request attempts / API expenditure | **0 / $0.00.** Only public docs and synthetic local transports used. |

The developer-provided FIN-BOUND-001 report says 310/310 deterministic executions passed; I treated that as prior-scope evidence and did not rerun tests. The pre-assessment worktree was clean at the stated commit; this assessment created only the eight requested documentation files.

## Installed runtime and complete request chain

Resolved dependencies queried 2026-12-10: OpenAI 2.14.0, Microsoft.Extensions.AI.OpenAI 10.11.0, Microsoft.Extensions.AI.Abstractions 11.0.1, System.ClientModel 1.15.0, Microsoft.Agents.AI and Workflows 1.28.0, Microsoft.Agents.AI.Hosting and DevUI 1.13.0-preview.260703.1, and Microsoft.ML.Tokenizers 2.0.0 transitively in the WebAPI graph. Target is net10.0; installed SDK 11.0.101, global.json requests 11.0.100 with latestPatch. Manifests: `src/AI.OpenAI/AI.OpenAI.csproj:9-21`, `src/Agents.WebAPI/Agents.WebAPI.csproj:10-24`, `tests/AgentEvaluationTests/AgentEvaluationTests.csproj:17-35`, `global.json:1-9`.

```text
ChatClientAgent / sequential Agent Framework workflow
 -> keyed UsageTrackingChatClient
 -> keyed OpenAIProcessingTierChatClient
 -> Microsoft.Extensions.AI.OpenAI adapter
 -> OpenAI.Chat.ChatClient (SDK 2.14.0)
 -> System.ClientModel pipeline (1.15.0)
 -> configured/default HTTP transport
```

The four keyed roles and middleware chain are in `src/Agents.WebAPI/Program.cs:27-67`. Provider client construction is in `src/AI.OpenAI/OpenAIServiceCollectionExtensions.cs:29-60`. Tier middleware fixes model and native tier/reasoning settings and rejects caller ModelId mismatch and caller `RawRepresentationFactory` (`src/AI.OpenAI/OpenAIProcessingTierChatClient.cs:90-138`). Usage tracking is outermost (`src/Agents.Runtime/Middleware/UsageTrackingChatClient.cs:26-90,93-263`); `UsageExecutionContext` carries execution/assignment IDs (`src/Agents.Runtime/Context/UsageExecutionContext.cs:5-28`). The sequential workflow is SRE -> SoftwareEngineer -> QAEngineer -> CTO (`src/Agents.WebAPI/Workflows/IncidentInvestigationWorkflow.cs:11-31`).

The custom `DelegationService` resolves the keyed CTO, SRE, SoftwareEngineer, or QAEngineer agents and calls `AIAgent.RunAsync` (`src/Organization.Application/Services/DelegationService.cs:48-96,165-171,238-305,348-394`). It allows up to five assignments, so one delegation can call CTO for the plan, as many as five employee assignments, and CTO for the final assessment: at most seven high-level agent runs. A single `ChatClientAgent.RunAsync` may itself make multiple chat calls for tool/function loops; the existing test confirms three calls for a CTO-plan/SRE/CTO-assessment path (`tests/AgentEvaluationTests/Usage/DelegationUsageIntegrationTests.cs:13-68`). The usage scope does not impose a request-call budget. All these agents use the same keyed `IChatClient` chain, so a middleware gate sees their normal calls; a final transport gate is still needed for raw SDK bypasses.

`Program.cs:121-123` only registers `IRequestCostBoundCalculator`; no policy provider, request middleware or attempt gate is present. `FinancialCompositionTests.cs:197-212` proves calculator DI resolution only. `FIN-BOUND-001` intentionally establishes pure calculation, not authentication, request enforcement, spending permission or budget reservation (`docs/evaluations/fin-bound-001/evaluation-report.md:101-107,192-211`).

Relevant source excerpts:

```csharp
// OpenAIProcessingTierChatClient.cs:90-119
var options = original?.Clone() ?? new ChatOptions();
// Caller model mismatch and RawRepresentationFactory are rejected.
options.ModelId = _configuredModel;
options.RawRepresentationFactory = _ => CreateNativeOptions();
```

```csharp
// OpenAIProcessingTierChatClient.cs:125-138
private static ChatCompletionOptions CreateNativeOptions()
{
    var options = new ChatCompletionOptions
    {
        ServiceTier = ChatServiceTier.Default
    };
    options.Patch.Set("$.reasoning_effort"u8, "none");
    return options; // no MaxOutputTokenCount is set
}
```

```csharp
// Program.cs:121-123
builder.Services.AddSingleton<
    IRequestCostBoundCalculator,
    RequestCostBoundCalculator>();
```

```csharp
// RequestCostBoundCalculator.cs:75-82, 95-107
if (!policy.BillingCoverageVerified)
{
    return Reject(input, policy,
        RequestCostBoundStatus.IncompleteBillingCoverage,
        "The policy does not cover all applicable charges.");
}

if (input.MaximumInputTokens is not long inputTokens ||
    input.MaximumOutputTokens is not long outputTokens ||
    input.MaximumAttempts is not int attempts ||
    !input.InputLimitVerified || !input.OutputLimitVerified ||
    !input.AttemptLimitVerified)
{
    return Reject(input, policy,
        RequestCostBoundStatus.UnverifiedLimits,
        "One or more request limits are unknown or unverified.");
}
```

These excerpts demonstrate that the arithmetic service correctly refuses missing evidence, but no current client invokes it before a provider call.

## Exact output-limit API and proof boundary

Installed reflection signatures:

```csharp
// Microsoft.Extensions.AI.Abstractions 11.0.1
public int? MaxOutputTokens { get; set; } // ChatOptions

// OpenAI 2.14.0
public int? MaxOutputTokenCount { get; set; } // OpenAI.Chat.ChatCompletionOptions

// Microsoft.Extensions.AI.OpenAI 10.11.0 adapter conversion
result.MaxOutputTokenCount ??= options.MaxOutputTokens;
```

The SDK method signatures include:

```csharp
Task<ClientResult<ChatCompletion>> CompleteChatAsync(
    IEnumerable<OpenAI.Chat.ChatMessage> messages,
    ChatCompletionOptions options,
    CancellationToken cancellationToken);

AsyncCollectionResult<StreamingChatCompletionUpdate> CompleteChatStreamingAsync(
    IEnumerable<OpenAI.Chat.ChatMessage> messages,
    ChatCompletionOptions options,
    CancellationToken cancellationToken);
```

The adapter calls the same `ToOpenAIOptions` conversion for both paths. Isolated synthetic transport through the current tier wrapper serialized `ChatOptions.MaxOutputTokens=17` as `"max_completion_tokens":17`; the body also included configured model, `service_tier=default`, and `reasoning_effort=none`. `ChatOptions.Clone()` preserved the numeric cap (verified). The adapter uses fill-if-absent mapping, so the current raw factory leaves the cap open and caller’s value passes through. Missing caller value leaves no output cap. The request abstraction allows host enforcement by setting a positive value, maxing at the documented 128,000, and verifying final serialized JSON. SDK XML says native limit includes visible output and reasoning tokens for applicable models. Model page documents GPT-6 Luna 128,000 maximum, reasoning support, text output and Chat Completions endpoint. This is documentation/serialization evidence, not actual provider-side enforcement proof.

Minimal host-authoritative usage concept (not implemented):

```csharp
var enforced = options?.Clone() ?? new ChatOptions();
enforced.MaxOutputTokens = policy.MaximumSupportedOutputTokens;
```

This is necessary but not sufficient: caller/native service discovery, custom adapter policies, and serialization mutations require a transport-level check too. Exact sources: OpenAI XML at `%USERPROFILE%\\.nuget\\packages\\openai\\2.14.0\\lib\\net10.0\\OpenAI.xml`; adapter source https://github.com/dotnet/extensions/blob/v10.11.0/src/Libraries/Microsoft.Extensions.AI.OpenAI/OpenAIChatClient.cs; abstraction source https://github.com/dotnet/extensions/blob/v11.0.1/src/Libraries/Microsoft.Extensions.AI.Abstractions/ChatCompletion/ChatOptions.cs.

## Input bounds and provider counts

GPT-6 Luna model page (updated 2026-05-18; checked 2026-12-10) documents 1,050,000 context, 922,000 max input, 128,000 max output; input modalities text/image, output text. The 272k threshold is where public pricing shifts from short to long context, not a current app-enforced token cap. `appsettings.json:13-29` uses maximum supported input 272000 and flags additional billing reconciliation true; the approval says this is accounting pricing only and excludes long context (`docs/research/gpt-6-luna-pricing-approval.md:65-76`).

The installed tokenizer dependency is transitive and has no verified exact GPT-6 Luna model mapping in this app; provider rendering/overhead, raw representations, tools, schemas, images/files and automatically inserted content make an approximate local token count unsuitable. OpenAI's public `POST /v1/responses/input_tokens` guide says it counts exact Responses payloads (including formatting/tools/images/files/conversations), but current model requests use Chat Completions and the installed SDK 2.14.0 has no input-token-count operation/type. It does not establish Chat Completions equivalence; it is also a provider request, unauthorized at current $0.00. Do not treat JSON bytes or character/4 as tokens. Context maximum could bound accepted requests only with full-content and rejected-request billing guarantees; those conditions are not evidenced. Refuse non-text/raw/file/image/audio/stateful/hosted-tool requests until bounded. Details: [input-token-bound-assessment.md](input-token-bound-assessment.md).

## Attempts and retries

`ClientPipelineOptions.RetryPolicy` is a writable `PipelinePolicy`; `ClientRetryPolicy(int maxRetries)` is in installed System.ClientModel 1.15.0. Synthetic HTTP 500 responses measured 4 sends with default policy, 3 with maxRetries=2, and 1 with maxRetries=0. Thus maxRetries excludes the initial send. `OpenAIClientOptions` inherits the retry property; current provider registration does not set it. M.E.AI adapter, usage wrapper and tier middleware do not retry themselves. MAF function calls and workflow agents make additional logical calls: existing synthetic test sees 2 model requests for a tool loop (`ProcessingTierCompositionIntegrationTests.cs:116-130`) and 4 for sequential workflow (`:133-145`).

To prove one transport attempt per `IChatClient` call, set `new ClientRetryPolicy(0)`, use no-retry transport, disable redirects, and enforce a final atomic send counter. To bound logical agent spend, also cap calls across each tool loop and complete workflow; SDK retry count alone is not enough. Treat a timeout/cancellation/lost response after send as potentially billable. Production redirect setting and provider billing/idempotency behavior remain unverified. See [retry-attempt-assessment.md](retry-attempt-assessment.md).

## Billing, policy, and bypasses

Approved catalog in `gpt-6-luna-pricing-approval.md:18-20,31-49,65-84` approves short-context accounting rates only: Standard input $0.10/M, cached $0.01/M, output $0.50/M; Fast rates are accounting-only and runtime setting rejects Fast. Public pricing checked 2026-12-10 lists cache-write rates (30m/12h), long-context premiums/rates, Fast/Flex/Batch/background, regional/FedRAMP +10%, Private Inference +40%, and provider tool fees. Model page names web search/file search/image generation/code interpreter/hosted shell/MCP tools; some have per-call charges. Approval and app config explicitly require additional billing reconciliation. No bound policy object is configured; `RequestCostBoundPolicy` has input/output rates, additional-per-attempt cost and a caller-provided `BillingCoverageVerified` bool (`src/Organization.Contracts/Financial/RequestCostBoundPolicy.cs:3-18`). Calculator correctly fails incomplete coverage (`RequestCostBoundCalculator.cs:75-82`) and unknown limits (`:95-107`). Keep that bool false.

Caller-controlled `MaxOutputTokens`, Tools/ToolMode, ResponseFormat, instructions, message contents, image/detail/raw representations and unsupported modalities can expand or change requests. Tier middleware protects ModelId and RawRepresentationFactory only; ChatOptions clone is shallow and messages are not snapshotted. M.E.AI OpenAI adapter exposes the raw native ChatClient and OpenAIRequestPolicies via `IChatClient.GetService`; the SDK has raw `BinaryContent` API; policy hooks and replaceable `OpenAIClientOptions.Transport` permit bypass. A final transport gate must validate the serialized request and forward the identical bytes; IChatClient admission alone is insufficient. See [billing-coverage-assessment.md](billing-coverage-assessment.md) and [request-bypass-assessment.md](request-bypass-assessment.md).

## Recommended implementation and files

Smallest useful design is provider-independent policy/input-bound interfaces and admission service, per-call `RequestCostBoundChatClient`, execution-scoped model-call/attempt budget, and OpenAI-specific final serialized-request gate. Proposed exact paths:

- `src/Organization.Application/Interfaces/Financial/IRequestCostBoundPolicyProvider.cs`
- `src/Organization.Application/Interfaces/Financial/IRequestInputTokenBounder.cs`
- `src/Organization.Application/Services/Financial/RequestCostBoundAdmissionService.cs`
- `src/Agents.Runtime/Context/RequestBoundExecutionContext.cs`
- `src/Agents.Runtime/Middleware/RequestCostBoundChatClient.cs`
- `src/AI.OpenAI/Transport/OpenAIRequestGateHandler.cs`
- `src/Agents.WebAPI/Configuration/RequestCostBoundPolicySettings.cs`
- modify `src/AI.OpenAI/OpenAIServiceCollectionExtensions.cs`, `src/AI.OpenAI/OpenAIProcessingTierChatClient.cs`, and `src/Agents.WebAPI/Program.cs` to compose host-controlled retry=0, redirect-disabled transport and the same guarded keyed chain.

Recommended order: `UsageTrackingChatClient -> RequestCostBoundChatClient -> OpenAIProcessingTierChatClient -> adapter -> SDK -> final gate`. Freeze request snapshot, resolve approved policy, reject unsupported features, acquire verified input cap, force host output cap, calculate; any missing/unverified/incomplete status throws before transport. Final gate verifies endpoint/model/tier/output/tool/modality/body fingerprint, atomically counts the transport attempt, then forwards the same body. A bounded result is not spending permission or a reservation. Streaming validates on enumeration before request dispatch and never refunds a dispatched attempt. Local policy is a separately approved immutable application-owned snapshot with ID, owner approval reference, effective dates/expiry, no hot replacement, startup fail-closed; keep separate from accounting pricing.

No SQL, EF, distributed service, cryptography, package upgrade, or new package is currently required. A verified compatible input-bound method and complete charge approval are gating dependencies. No FIN-BUDGET-001 artifact was found in the repository; if that effort supplies spending authorization/reservation, treat it as a separate explicit contract. FIN-BOUND-001 is only the pure calculator foundation.

## Required tests / evidence classes

Reuse `SyntheticOpenAIResponseHandler` and `ExternalProviderRequestGuard` (`tests/AgentEvaluationTests/Infrastructure/SyntheticOpenAIResponseHandler.cs:7-35`; `SyntheticIntegrationTestHost.cs:82-107`). Required deterministic tests include output cap serialization/override rejection across stream/nonstream, missing input bound and incomplete coverage causing zero sends, every retry/redirect/attempt count, immutable request mutation rejection, raw native/service-discovery bypass rejection, function loops, structured output, each sequential agent, delegation, execution budget, abandoned/cancelled streaming, policy expiry/provenance and all four keyed DI chains. Never use a live provider request to validate this work.

Classification: output API and retry signatures **verified against installed SDK**; request body and retry sends **verified through synthetic transport**; model limits and pricing **documented provider behavior**; context maximum as billing bound **inferred/conditional**; M.E.AI loop two/four calls **verified by installed-package synthetic integration tests**; provider-side enforcement, rejected-request billing and current-account premiums **unverified/blocked**; full input bound and coverage **blocked**.

## Sources and final control

Provider sources checked 2026-12-10:

- Model: https://developers.openai.com/api/docs/models/gpt-6-luna (updated 2026-05-18).
- Pricing: https://developers.openai.com/api/docs/pricing (no publication date shown).
- Token counting: https://developers.openai.com/api/docs/guides/token-counting.
- Prompt caching: https://developers.openai.com/api/docs/guides/prompt-caching.
- Rate limits / spend limits: https://developers.openai.com/api/docs/guides/rate-limits and https://developers.openai.com/api/docs/guides/spend-limits.
- Function calling: https://developers.openai.com/api/docs/guides/function-calling.

**Final control:** no provider request attempts occurred; external API expenditure remains $0.00. Do not implement remediation or enable provider execution based only on a successful calculator result. Return control to the developer.
