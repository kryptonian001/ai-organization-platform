# Identified Deficiencies — Token Consumption Tracking

These findings are based on source inspection and deterministic mock tests. No application or test code was changed.

## High — Incomplete agent coverage from unkeyed client resolution

`Agents.WebAPI/Program.cs` registers tracking wrappers as keyed `IChatClient` services. The CTO agent explicitly resolves the keyed wrapper. In `Agents.WebAPI/Agents/IncidentWorkflowAgents.cs`, SRE, SoftwareEngineer, and QAEngineer instead resolve unkeyed `IChatClient`; that is the raw client registered by `AddChatClient(chatClient)`. Their real chat requests therefore bypass the tracking decorator. The workflow composes these agents, so its worker calls are likewise untracked. Keyed wrapper instances exist for those roles but are not consumed by those agent factories.

## High — Other provider surfaces bypass the decorator

`AddOpenAIResponses()` and `AddOpenAIConversations()` register/map additional OpenAI APIs that are not routed through `UsageTrackingChatClient`. Any usage through those endpoint integrations is outside the observed recorder path. The current record schema and tests do not establish comprehensive provider-level/account-level reconciliation.

## Medium — Workflow execution lacks execution correlation scope

`DelegationService.ExecuteAsync` correctly establishes an execution scope, and assignment execution nests an assignment scope. The incident workflow endpoint invokes the workflow agent directly without an `IUsageExecutionContext` scope. Any chat records on that path (once client wiring is accounted for) would not carry a workflow execution ID or assignment ID. Current source evidence also does not show correlation from external workflow/agent IDs into the usage context.

## Medium — Usage recorder failures can replace provider exceptions

Both non-streaming and streaming paths call `RecordUsage` in `finally`. An exception from `IUsageRecorder.Record` can supersede an exception already propagating from the provider. The in-memory recorder is a simple concurrent queue, but the interface permits other implementations and the wrapper has no explicit protection or policy for recorder failures.

Streaming has an additional masking path: `enumerator.DisposeAsync()` runs in `finally`; if disposal throws while a provider/stream exception is already active, the disposal exception can replace the original. The catch/rethrow marks the record failed/cancelled but does not preserve the original exception as the thrown exception.

## Medium — Streaming totals depend on provider update semantics

The streaming wrapper adds every encountered `UsageContent.Details` to one `UsageDetails`. This correctly supports split usage data if updates are incremental, but there is no provider-contract test showing whether repeated/cumulative usage frames can occur. If they do, addition may overcount. Only one synthetic usage frame is covered.

## Medium — Recorder is volatile, process-local storage

`InMemoryUsageRecorder` is thread-safe for concurrent appends and filters, but records exist only in process memory. They are lost on restart and do not provide durable retention, multi-instance aggregation, tenant isolation, access controls, or reconciliation with provider invoices. `GetRecords()` returns all recorded metadata.

## Low — CLI test command requires runner configuration

The project targets `net10.0`, references xUnit v3 4.0.4 / Microsoft.Testing.Platform, and the installed SDK is 11.0.100. Plain `dotnet test` attempted the VSTest target and failed with the message that MTP requires opting into the new test experience (via global.json). The Visual Studio runner successfully executed all 41 cases, so this is a CLI invocation/configuration limitation rather than a test failure.

## Sensitive-data exposure assessment

The `TokenUsageRecord` schema does not store prompts, completions, messages, credentials, or raw exception messages; it stores IDs, agent/provider/model labels, counts, timing/status, and exception type. This limits direct content exposure. The Development-only `/test/usage` endpoints return all in-memory records without visible authorization in the inspected source; exposing execution IDs, role/model metadata, and usage/timing information may still be sensitive. This evaluation did not start the Web API or probe endpoints.

## Accounting boundary

These tests verify synthetic usage metadata from mock responses, not actual provider billing or requests. Unknown usage remains null, which is preferable to fabricating zero, but completeness, provider-side adjustments, retries, tool billing, cached-token pricing, and invoice reconciliation are unverified. No API budget enforcement exists in this evaluation, and none should be inferred.