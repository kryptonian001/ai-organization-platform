# FIN-PRICING-001 — SDK Capability Assessment

**Assessment date:** 2026-12-12

## Installed package versions

| Component | Declared/resolved version | Evidence |
|---|---|---|
| OpenAI | 2.14.0 | `src/AI.OpenAI/AI.OpenAI.csproj` and `src/AI.OpenAI/obj/project.assets.json` |
| Microsoft.Extensions.AI | 10.11.0 | transitive/resolved from `Microsoft.Extensions.AI.OpenAI 10.11.0` |
| Microsoft.Extensions.AI.Abstractions | 11.0.1 | direct package in application/runtime/OpenAI projects; project assets |
| Microsoft Agent Framework | Microsoft.Agents.AI 1.28.0, Workflows 1.28.0 | direct package references |
| System.ClientModel | 1.15.0 | transitive dependency of OpenAI 2.14.0 in project assets |

Other Agent Framework packages include DevUI/Hosting 1.13.0 preview 260703.1 in the Web API project. They do not change the underlying ChatCompletions usage path for this assessment.

## Exact native abstractions

### Microsoft.Extensions.AI.Abstractions 11.0.1

Verified from `C:\Users\josep\.nuget\packages\microsoft.extensions.ai.abstractions\11.0.1\lib\net10.0\Microsoft.Extensions.AI.Abstractions.xml`:

- `Microsoft.Extensions.AI.UsageDetails.InputTokenCount`
- `UsageDetails.OutputTokenCount`
- `UsageDetails.TotalTokenCount`
- `UsageDetails.CachedInputTokenCount`: cached input is counted as part of input
- `UsageDetails.ReasoningTokenCount`: reasoning is counted as part of output
- `UsageDetails.AdditionalCounts`
- `ChatResponse.ModelId`
- `ChatResponse.Usage`
- `ChatResponseUpdate.ModelId`
- `ChatResponseUpdate.AdditionalProperties`

Source locations:

- `src/Agents.Runtime/Middleware/UsageTrackingChatClient.cs`: captures `response.Usage`, `response.ModelId`, and processing tier from `response.AdditionalProperties`
- `src/Agents.Runtime/Middleware/UsageTrackingChatClient.cs`: captures streaming update model, usage content, and tier properties
- `src/Organization.Contracts/Usage/TokenUsageRecord.cs`: maps counts and model/tier/status

### OpenAI 2.14.0 Chat types

Verified from `C:\Users\josep\.nuget\packages\openai\2.14.0\lib\net10.0\OpenAI.xml`:

- `OpenAI.Chat.ChatTokenUsage.InputTokenCount`
- `OpenAI.Chat.ChatTokenUsage.OutputTokenCount` (combined reasoning plus conventional output)
- `OpenAI.Chat.ChatTokenUsage.TotalTokenCount`
- `OpenAI.Chat.ChatTokenUsage.InputTokenDetails` / `ChatInputTokenUsageDetails.CachedTokenCount`
- `OpenAI.Chat.ChatTokenUsage.OutputTokenDetails` / `ChatOutputTokenUsageDetails.ReasoningTokenCount`
- `OpenAI.Chat.ChatCompletionOptions.MaxOutputTokenCount`: upper bound including visible and reasoning tokens
- `OpenAI.Chat.ChatCompletionOptions.ReasoningEffortLevel`
- `StreamingChatCompletionUpdate.Usage`: usage is present only in the last streaming update
- Chat completion/model-factory overloads expose nullable service tier metadata and model IDs

`Microsoft.Extensions.AI.OpenAI 10.11.0` XML contains `OpenAIResponsesChatClient.ToUsageDetails`, but no equivalent Chat-Completions mapping member was found in the XML search. The repository's Chat usage mapping must therefore be verified through runtime behavior/tests or custom additional metadata.

## Capability matrix

| Capability | OpenAI SDK | M.E.AI abstraction | Repository | Classification |
|---|---|---|---|---|
| Input tokens | Native `ChatTokenUsage.InputTokenCount` | Native `UsageDetails.InputTokenCount` | `TokenUsageRecord.InputTokens` | Native and exposed |
| Output tokens | Native `ChatTokenUsage.OutputTokenCount` | Native `UsageDetails.OutputTokenCount` | `TokenUsageRecord.OutputTokens` | Native and exposed |
| Total tokens | Native `ChatTokenUsage.TotalTokenCount` | Native `UsageDetails.TotalTokenCount` | `TokenUsageRecord.TotalTokens` | Native and exposed |
| Cached-read tokens | Native `ChatInputTokenUsageDetails.CachedTokenCount` | Native `UsageDetails.CachedInputTokenCount` | `TokenUsageRecord.CachedInputTokens` | Native and exposed |
| Cache-write tokens | API prompt-caching guide has `cache_write_tokens`; SDK XML did not expose a verified Chat property | No verified public abstraction property found | Not present | Unverified / native SDK but not exposed, requiring custom/raw evidence |
| 30m vs 12h write category | Official API usage details report detailed TTL components in supported Responses usage. No Chat 2.14 native property was verified | No verified public property found | Not present | Unsupported by current repository; custom implementation required |
| Reasoning tokens | Native `ChatOutputTokenUsageDetails.ReasoningTokenCount` | Native `UsageDetails.ReasoningTokenCount` | Not present | Native but not exposed through current repository contract |
| Reasoning effort | Native `ChatCompletionOptions.ReasoningEffortLevel` | IChatClient options/AdditionalProperties may vary | Not captured | Available through an existing extensibility mechanism; not persisted by repository usage record |
| Max output includes reasoning | Native SDK XML explicitly documents | No separate M.E.AI verified field found | `MaxOutputTokens=2048` transport policy | Native SDK; repository cap exposed only as separate policy value |
| Actual model | Chat completion/model factory metadata and update metadata | `ChatResponse.ModelId`, `ChatResponseUpdate.ModelId` | `TokenUsageRecord.ActualModel` | Native and exposed |
| Actual service tier | Native nullable service-tier metadata in Chat completion/update factory overloads was found | No universal M.E.AI top-level property; `AdditionalProperties` is available | Organization-specific key `Organization.ActualProcessingTier` | Requires provider-to-abstraction mapping/custom implementation |
| Streaming usage | Native `StreamingChatCompletionUpdate.Usage`, last update only | Usage content and `UsageDetails` abstraction | Streaming accumulator and usage content; single report ambiguity | Native and partially exposed; custom aggregation required |
| Streaming model/tier | Update/model/service-tier metadata available in SDK type overloads | Update ModelId/AdditionalProperties | Update model and tier accumulator | Native but tier mapping custom |
| Provider request ID | Official API overview: `x-request-id`; SDK/top-level result extensibility | No verified top-level M.E.AI property found | Not present | Available through custom System.ClientModel/pipeline/raw response metadata |
| Client request ID | Official API supports `X-Client-Request-Id` | No verified top-level property | Not sent/preserved | Requires custom implementation |
| Cache retention option | Official API reference; SDK has prompt breakpoint/cache options only where native generated API surface provides them | Not a M.E.AI top-level field | Not captured | Requires custom implementation; retained repository does not send it |
| Provider-reported expenditure | Official usage provides tokens, not a token-cost amount in the SDK usage types | No M.E.AI cost field found | `UsageCostRecord` is repository-calculated only | Unsupported by SDK usage metadata; provider invoice/export required |
| Long-context actual threshold | Usage gives actual input count, but no context-band result field | Usage has input count | Catalog can infer with input count | Available by custom pricing adapter after metadata/price catalog |

## FIN-PRICING-002A propagation status

Native availability and end-to-end propagation are separate findings. FIN-PRICING-002A supplies synthetic Chat Completions responses and tests the exact installed SDK, M.E.AI adapter, application composition, streaming accumulator and usage recorder. Native XML/API presence alone is not treated as verified propagation.

Actual 002A evidence: input, output, total, cached read and reasoning propagate through the SDK and M.E.AI adapter; actual model and tier propagate; cache-write and retention breakdown do not propagate through typed SDK/M.E.AI usage fields; request IDs remain transport/header metadata. Streaming final usage propagates, missing final usage remains unknown, and multiple usage reports require explicit accumulator handling. See `docs/evaluations/FIN-PRICING-002A/EVALUATION-REPORT.md`.

## Provider propagation trace

```text
OpenAI ChatCompletion / StreamingChatCompletionUpdate
  -> OpenAI SDK ChatTokenUsage
  -> Microsoft.Extensions.AI.OpenAI adapter
  -> ChatResponse.Usage / ChatResponseUpdate UsageContent
  -> UsageTrackingChatClient
  -> TokenUsageRecord
  -> UsageCostCalculator
  -> UsageCostRecord / UsageCostSummary
```

Verified mapping:

- OpenAI input, output, total and cached usage are represented in SDK usage types.
- M.E.AI maps or exposes them as `UsageDetails` for the abstraction path.
- `UsageTrackingChatClient.RecordUsage` reads input/output/total/cached and model.
- `UsageCostCalculator` chooses actual model/tier when available, otherwise requested values.
- Unknown and pricing/status data are converted to `UsageCostRecord` and aggregated.

## Unsupported or lost metadata

1. Cache-write token count and 30m/12h write components are not represented in `TokenUsageRecord`.
2. Reasoning count is in native usage details but is not stored in `TokenUsageRecord`.
3. Cache retention category is not stored.
4. Actual service tier is stored only from a custom AdditionalProperties key, not a typed provider result contract.
5. Provider request ID and client request ID are absent.
6. Provider-reported expenditure and detailed provider line items are absent.
7. Chat Completions API response headers and pipeline metadata are not captured by the repository's usage contract.
8. Actual regional processing/endpoint is absent.
9. Streaming final usage ambiguity is handled but multiple reports are collapsed to null rather than preserved as separate reports.

## System.ClientModel extensibility

The resolved System.ClientModel 1.15.0 package is the transport foundation used by OpenAI 2.14.0. It can expose pipeline/request/response mechanisms, but this repository does not implement a custom pipeline capture. Official API guidance confirms `x-request-id`, client request ID, and response headers are available; this is a custom implementation area, not an existing M.E.AI usage property.

## Classification summary

- Native and exposed: input, output, total, cached reads, reasoning details, model ID, streaming usage type.
- Native but not exposed through current repository: reasoning count, actual service tier typed mapping, cache write if only raw usage, request IDs through transport metadata.
- Existing extensibility mechanism: `AdditionalProperties`, `AdditionalCounts`, raw SDK representations, custom pipeline/policy metadata.
- Requires custom implementation: cache writes/TTL, actual tier normalization, request IDs, regional endpoint, provider expenditure reconciliation.
- Unsupported: provider-reported expenditure in current usage abstraction and immutable billing adapter in current contracts.
