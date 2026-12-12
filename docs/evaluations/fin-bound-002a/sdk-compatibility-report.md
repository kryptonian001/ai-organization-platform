# FIN-BOUND-002A — SDK compatibility report

**Assessment date:** 2026-12-10  
**Branch / commit:** `feature/fin-bound-002` / `f0250491a3afee7ef4457aa3073949bd88319872`  
**Scope:** Read-only inspection plus isolated synthetic HTTP probes. No external provider call was made.

## Installed versions

| Component | Resolved version / evidence |
|---|---|
| .NET SDK | 11.0.101 (global.json requests 11.0.100 with latestPatch roll-forward) |
| Target framework | net10.0 |
| `OpenAI` | 2.14.0 |
| `Microsoft.Extensions.AI.OpenAI` | 10.11.0 |
| `Microsoft.Extensions.AI.Abstractions` | 11.0.1 |
| `System.ClientModel` | 1.15.0 |
| `Microsoft.Agents.AI` / Workflows | 1.28.0 |
| M.AI Hosting / DevUI | 1.13.0-preview.260703.1 |
| `Microsoft.ML.Tokenizers` | 2.0.0, transitive in the WebAPI graph; not a direct AI.OpenAI dependency |

Package manifests: `src/AI.OpenAI/AI.OpenAI.csproj:9-21`, `src/Agents.WebAPI/Agents.WebAPI.csproj:10-24`, and `tests/AgentEvaluationTests/AgentEvaluationTests.csproj:17-35`. Resolved versions were queried from the installed restore graph on 2026-12-10.

## Current execution chain

For each of four keyed roles (CTO, SRE, SoftwareEngineer, QAEngineer), the application registers:

```text
ChatClientAgent / workflow agent
  -> keyed IChatClient: UsageTrackingChatClient
    -> keyed OpenAIProcessingTierChatClient
      -> Microsoft.Extensions.AI.OpenAI IChatClient adapter
        -> OpenAI.Chat.ChatClient (OpenAI 2.14.0)
          -> System.ClientModel ClientPipeline (1.15.0)
            -> configured/default PipelineTransport
```

The WebAPI creates the four keys and wraps each tier client with usage tracking in `src/Agents.WebAPI/Program.cs:27-67`. `src/AI.OpenAI/OpenAIServiceCollectionExtensions.cs:29-60` constructs the SDK `ChatClient` and adapter. The tier middleware clones options, rejects a mismatched model and caller `RawRepresentationFactory`, fixes the model, and supplies its own native-options factory in `src/AI.OpenAI/OpenAIProcessingTierChatClient.cs:90-138`. `UsageTrackingChatClient` is the outer wrapper and records success, failure, cancellation, and streamed usage in `src/Agents.Runtime/Middleware/UsageTrackingChatClient.cs:26-90,93-263`. `UsageExecutionContext` supplies AsyncLocal execution/assignment IDs (`src/Agents.Runtime/Context/UsageExecutionContext.cs:5-28`).

`Program.cs:121-123` registers the cost calculator only; no pre-call bound/admission middleware or trusted bound policy is registered. Four keyed ChatClientAgents are wired by `ExecutiveAgentExtensions.cs:10-55` and `IncidentWorkflowAgents.cs:8-44`. The sequential workflow is SRE -> SoftwareEngineer -> QAEngineer -> CTO (`IncidentInvestigationWorkflow.cs:11-31`).

## Output-token API and mapping

Installed assembly reflection and package XML confirm these exact nullable properties:

```csharp
// Microsoft.Extensions.AI.Abstractions 11.0.1
public int? MaxOutputTokens { get; set; } // ChatOptions

// OpenAI 2.14.0
public int? MaxOutputTokenCount { get; set; } // OpenAI.Chat.ChatCompletionOptions
```

High-level SDK signatures observed in the installed assembly include:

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

The adapter v10.11.0 source uses `ToOpenAIOptions(options)` for both response paths and contains:

```csharp
result.MaxOutputTokenCount ??= options.MaxOutputTokens;
```

That is a *fill-if-absent* mapping: an adapter-native `ChatCompletionOptions.MaxOutputTokenCount` supplied by its raw factory takes precedence; otherwise `ChatOptions.MaxOutputTokens` becomes the native value. The current tier factory creates `ChatCompletionOptions` without setting `MaxOutputTokenCount`, so a caller-supplied `ChatOptions.MaxOutputTokens` passes through. The middleware presently neither requires nor caps it. Its current native settings are `ServiceTier = ChatServiceTier.Default` and `reasoning_effort=none` (`OpenAIProcessingTierChatClient.cs:125-138`).

Synthetic transport evidence (installed SDK + adapter, no network): `MaxOutputTokens=17` through the actual existing tier wrapper produced request JSON containing `"max_completion_tokens":17`, `"model":"gpt-6-luna"`, `"service_tier":"default"`, and `"reasoning_effort":"none"`. This proves local SDK serialization, not that a live provider accepted or enforced it. A synthetic request with `Reasoning.Effort=High` still serialized `reasoning_effort=none` under this wrapper.

OpenAI SDK 2.14.0 `OpenAI.xml` describes the native property as an upper bound including visible output and, on applicable models, reasoning tokens. Public GPT-6 Luna documentation lists 128,000 max output tokens, reasoning support, text output, and Chat Completions support. This is documented provider behavior, not live verification. Recommended request validation: require a positive cap, set it from host policy (not the caller), cap it at 128,000, and verify the final serialized `max_completion_tokens` at transport. Leave it present for both streaming and nonstreaming.

`ChatOptions.Clone()` copies scalar `MaxOutputTokens` exactly; this was verified via reflection and a value-preserving clone probe. The v11.0.1 source says the clone is shallow for collections; it copies the `Tools` list, `StopSequences`, and `AdditionalProperties` dictionary, but collection elements remain shared. Thus cloning preserves the numeric output cap but is not a deep immutable request snapshot.

## Function tools and structured output

The adapter merges `ChatOptions.Tools`, `ToolMode`, `AllowMultipleToolCalls`, and `ResponseFormat` into native options without changing `MaxOutputTokenCount`. The same `ToOpenAIOptions` helper is called in streaming and nonstreaming code. Synthetic app tests prove structured output serializes `response_format` and a tool loop issues two independently observed model requests (`ProcessingTierCompositionIntegrationTests.cs:101-130`). Neither result proves provider-side output enforcement. Native tool/response-format options created by a raw options factory can set the cap first, but the existing tier middleware rejects caller factories; its *own* factory currently leaves the cap unset.

## Evidence and limits

| Capability | Classification | Evidence / limit |
|---|---|---|
| `ChatOptions.MaxOutputTokens` nullable `int` | Verified against installed SDK | Reflection against 11.0.1 assembly; exact source tag `v11.0.1`. |
| Native `MaxOutputTokenCount` nullable `int` | Verified against installed SDK | Reflection + OpenAI 2.14.0 XML member documentation. |
| Mapping to `max_completion_tokens` | Verified through synthetic transport | Captured serialized body from current wrapper. No live request. |
| Streaming maps through same conversion helper | Verified against exact adapter source | v10.11.0 source; integration tests separately exercise streaming tier serialization. No separate max-token streaming capture was run. |
| GPT-6 Luna supports output limit / 128k ceiling | Documented provider behavior | Model documentation; no provider-side test. |
| Reasoning counted against native output limit | SDK-documented; model capability documented | OpenAI XML wording plus model reasoning support; live provider behavior unverified. |
| Provider actually honors the parameter | Unverified | Synthetic serialization cannot prove the live service enforces it. |
| A bounded output cap is currently imposed by application | Unsupported in current composition | Existing middleware passes a caller cap through and leaves it null if omitted. |

## Sources

- Exact installed package XML: `C:\Users\josep\.nuget\packages\openai\2.14.0\lib\net10.0\OpenAI.xml` (`ChatCompletionOptions.MaxOutputTokenCount`); `C:\Users\josep\.nuget\packages\microsoft.extensions.ai.abstractions\11.0.1\lib\net10.0\Microsoft.Extensions.AI.Abstractions.xml`.
- Adapter exact-version source: https://github.com/dotnet/extensions/blob/v10.11.0/src/Libraries/Microsoft.Extensions.AI.OpenAI/OpenAIChatClient.cs (checked 2026-12-10).
- ChatOptions exact-version source: https://github.com/dotnet/extensions/blob/v11.0.1/src/Libraries/Microsoft.Extensions.AI.Abstractions/ChatCompletion/ChatOptions.cs (checked 2026-12-10).
- GPT-6 Luna model page: https://developers.openai.com/api/docs/models/gpt-6-luna (page says updated May 18, 2026; checked 2026-12-10).
- Adapter/app test evidence: `tests/AgentEvaluationTests/Usage/ProcessingTierCompositionIntegrationTests.cs:101-130`; `tests/AgentEvaluationTests/Infrastructure/SyntheticOpenAIResponseHandler.cs:7-35`.
