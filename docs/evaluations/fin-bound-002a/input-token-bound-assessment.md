# FIN-BOUND-002A — Input-token bound assessment

**Verified:** 2026-12-10. No external provider requests were made.

## Determination

A reliable local pre-execution maximum for *billable* GPT-6 Luna input is **not established**. The policy's maximum supported input count (272,000) is an accounting-policy/catalog field, not evidence that the actual rendered request has been counted or constrained. The public model page lists a 1,050,000-token context window, maximum input of 922,000 tokens, and 128,000 maximum output. Those figures can describe the upper limit for accepted model input under the documented model contract, but do not by themselves establish the actual token count of a particular serialized request, a cap before dispatch, or the billing treatment of over-limit/rejected attempts.

## Available approaches

| Candidate | Finding | Use as verified pre-call upper bound? |
|---|---|---|
| Local tokenizer | `Microsoft.ML.Tokenizers` 2.0.0 is a transitive WebAPI dependency, not an AI.OpenAI direct dependency; this app does not use it. No exact GPT-6 Luna encoding/model mapping was found or verified. Even exact text tokenization would omit provider rendering, image/file expansion, schemas, and service-added content. | No. Model compatibility and full request overhead are unverified. |
| Provider input-token counting | Current public token-counting guide documents `POST /v1/responses/input_tokens`; it claims exact count for Responses API input including formatting, instructions, messages, images, files, tools, and conversations. SDK 2.14.0 inspection found no exported input-token-count operation/type (usage details are present, not the count request). The route counts Responses input; current application sends Chat Completions. The exact Chat Completions serialization equivalence and exact GPT-6 Luna route support are not established. The count call itself is an external request and is prohibited under the present $0 authorization. | Not for this integration now. Potential future path only after API/model/request equivalence, billing, and authorization are established. |
| Context/model input maximum | Provider docs: 922,000 maximum input tokens; context window 1,050,000; max output 128,000. | Bounds documented accepted model input only if the service's limit covers all billed input and the service rejects over-limit input without charge. The latter billing condition is not established by cited evidence, and it does not preflight-count a caller's request. |
| Serialized JSON size | It measures bytes, not provider tokens. JSON contains roles, encoded content, and structure that do not map one-to-one to billable tokens; remote file/image references may expand without the JSON body carrying their content. | No. No complete mathematical bound on provider-rendered or billed tokens follows from byte count alone. |
| Character count / 4 (or similar) | Approximate heuristic only. | Explicitly not a verified upper bound. |

## What the actual client can add or transform

The exact-version M.E.AI OpenAI adapter may prepend `ChatOptions.Instructions` as a system message; converts every supplied message and function result; serializes function arguments as JSON; maps function declarations/tool schemas and structured-output JSON schemas; passes raw OpenAI message/content representations through; and recognizes image URIs/data, audio, PDF, and hosted file content (`OpenAIChatClient.cs` v10.11.0). These transformations introduce provider-format tokens that a simple text tokenizer does not count. A tool loop then appends model-returned tool calls and application tool results before the next request. The current four-role workflow supplies distinct agent instructions and can carry history across turns.

Provider-managed conversation state/background continuation, hidden/provider-added instructions, model-side safety or routing content, and rendered message overhead are not fully observable from the application request. Current app is Chat Completions and the wrapper sets fixed `reasoning_effort=none`; this reduces some variability but does not prove that all provider-added content is absent. `ChatOptions.Clone()` only shallow-copies collection elements, and message input is passed through without materializing/freeze-copying it.

## Request features that must be refused until independently bounded

At minimum, refuse non-text and provider-expanded inputs (images, audio, PDFs/files, hosted file IDs, arbitrary raw message/content representations), provider-managed conversation/continuation/background state, unknown message roles/content kinds, and any undocumented provider tool. Also reject unbounded or caller-mutable function definitions/results, structured-output schemas, instructions, and conversation history unless the exact frozen serialized content is included in a verified bound method. The simplest initial allow-list is immutable plain-text messages and application-approved bounded function schemas/results, with explicit byte/count limits plus a verified token upper-bound mechanism; byte caps alone still do not establish token caps.

The current adapter has support for additional content even though the configured GPT-6 Luna model page lists text/image input and text output. Audio, file, and hosted content should be rejected for this model unless both endpoint support and worst-case billing are established. The model's input modality list does not mean image cost is fixed or small; resolution/patch processing can consume variable input tokens.

## Conditions for using the model context ceiling

A documented 922k maximum might serve as a conservative cap for *accepted input tokens* only if all of these are evidenced and enforced:

1. The host fixes the exact model/snapshot and Chat Completions endpoint.
2. All client-supplied messages, instructions, tools, schemas, tool results, and modalities are bounded or rejected; provider-managed state and content are disabled.
3. Provider guarantees the 922k limit applies to the complete billed input representation, including all internal formatting/overhead.
4. Provider confirms requests over that limit cannot incur input charges (or provides a separately bounded worst-case charge for them).
5. The final outgoing request cannot be mutated between validation and transmission, and the price policy covers the full range of accepted input, including the >272k long-context rates.

Conditions 2–5 are not met or verified here. The selected catalog's `MaximumSupportedInputTokens=272000` matches the long-context pricing threshold, but the actual runtime has no such request enforcement. A context ceiling is therefore not a sufficient substitute for the missing trusted input limit.

## Existing financial gate

`RequestCostBoundInput` requires nullable max input/output/attempt counts and three verification flags (`src/Organization.Contracts/Financial/RequestCostBoundInput.cs:3-14`). `RequestCostBoundCalculator.Calculate` returns `UnverifiedLimits` when a maximum is absent or unverified (`src/Organization.Application/Services/Financial/RequestCostBoundCalculator.cs:95-107`). This is correct fail-closed behavior. `RequestCostBoundPolicy`'s 272k numeric field must not be copied into an input as if it were the count of an actual request.

## Evidence classification and sources

- **Verified against installed SDK:** SDK package graph and absence of an input-token-count API/type in OpenAI 2.14.0 assembly reflection; exact adapter behavior in source tag v10.11.0.
- **Documented provider behavior:** model limits/modalities at https://developers.openai.com/api/docs/models/gpt-6-luna (updated May 18, 2026; checked 2026-12-10); token-counting guide at https://developers.openai.com/api/docs/guides/token-counting (checked 2026-12-10).
- **Inferred:** context ceiling may cap accepted input if it covers complete billable rendering.
- **Blocked:** a verified local/request-specific billable-input upper bound; provider billing of rejected oversized requests; Chat Completions equivalence of Responses input counting.
- **Not evidence:** character/4, local tokenizer without exact model/rendering compatibility, or synthetic JSON capture as a provider token count.
