# Token Consumption Tracking — Independent Evaluation Brief

**Evaluation date:** 2026-12-05  
**Purpose:** Independently assess the implemented token-consumption recording path and its deterministic evidence. This review did not modify source, tests, configuration, packages, or architecture.  
**Authorization limits respected:** no live AI agents invoked, no Web API started, no OpenAI/external provider calls, and no budget enforcement work. Evaluation API expenditure: **$0.00**.

## Executive determination

The implementation contains useful, test-passing tracking primitives: typed token records, an application recorder abstraction, a concurrent in-memory recorder, async-flow execution context, and a chat-client decorator covering synchronous responses and streaming. Mocked evidence confirms token field handling, unique request identities, model attribution, failure/cancellation statuses, stream completion/abandonment, concurrent context isolation, recorder concurrency, and delegation correlation.

However, **token tracking is not production-ready**. At least three of the four agent-role registrations used in the incident workflow bypass the keyed tracked clients; OpenAI Responses and Conversations integrations are also separate from the decorator. Workflow calls are not correlated by an execution scope. Data is volatile and no provider invoice/billing reconciliation or durable multi-instance accounting is established. This report does not claim API budget enforcement.

## Build and installed package versions

- Full solution build via Visual Studio `run_build`: **successful**.
- Target framework across inspected projects: `net10.0`.
- Installed SDK: **.NET SDK 11.0.100**, MSBuild 18.12.2; installed .NET 10 runtime includes `Microsoft.NETCore.App 10.0.15` and `Microsoft.AspNetCore.App 10.0.15`.
- Project compatibility: all projects compile successfully with the target framework and resolved packages installed in this environment.
- Resolved test packages: `Microsoft.NET.Test.Sdk 18.12.0`, `Moq 4.21.0`, `xunit.v3 4.0.4`, `xunit.runner.visualstudio 4.0.2`, `Microsoft.Extensions.AI.Abstractions 11.0.1`, `Microsoft.Agents.AI 1.28.0`, `Microsoft.Agents.AI.OpenAI 1.28.0`, `Microsoft.Agents.AI.Workflows 1.28.0`, `OpenTelemetry.Api 1.21.0`, `coverlet.collector 10.1.1`.
- Resolved Web API agent package versions: `Microsoft.Agents.AI 1.28.0`; `Microsoft.Agents.AI.DevUI` and `.Hosting 1.13.0-preview.260703.1`; `.Hosting.OpenAI 1.13.0-alpha.260703.1`; `.OpenAI` and `.Workflows 1.28.0`; `Microsoft.Extensions.AI.Abstractions 11.0.1`; `OpenTelemetry.Api 1.21.0`.
- Relevant transitive versions observed: `Microsoft.Extensions.AI 10.11.0`, `OpenAI 2.14.0`, `Microsoft.Agents.AI.Abstractions 1.28.0`, and `Microsoft.Testing.Platform 2.5.3`.

**Test runner caveat:** plain `dotnet test` attempted the VSTest route and failed with Microsoft.Testing.Platform's message that .NET 10 SDK and later require opting into the new `dotnet test` experience (e.g. through global.json). No repository configuration was changed. Visual Studio Test Explorer ran the tests successfully: **41 passed, 0 failed, 0 skipped**. This is a CLI runner/configuration compatibility issue, not evidence of failed test assertions.

## Expected and actual test inventory

| Inventory | Expected | Actual | Result |
|---|---:|---:|---|
| Usage tracking (USG-001–USG-018) | 18 | 18 | All passed |
| Existing delegation regressions | 23 | 23 | All passed |
| **Total** | **41** | **41** | **41 passed; 0 failed; 0 skipped** |

Execution was via Visual Studio Test Explorer and the tests are deterministic/mock-only. `AgentTestFixture`, `MockChatClientFactory`, and direct usage tests use Moq-backed clients and synthetic `ChatResponse`/stream responses; no external provider request is in the test path. The build compiled code only and did not execute the Web API.

### USG-001 through USG-018

| ID | Test | Result | Verified behavior |
|---|---|---|---|
| USG-001 | `UsageTrackingTests.USG_001_RecordsReportedTokenCounts` | PASS | Input 100, output 50, total 150, cached input 20; agent/provider; requested and actual models; completed status and non-streaming flags. |
| USG-002 | `UsageTrackingTests.USG_002_MissingUsageRemainsUnknown` | PASS | Missing counts stay `null`; not mistaken for zero. |
| USG-003 | `UsageTrackingTests.USG_003_ZeroTokensRemainKnown` | PASS | Explicit zero counts remain known and distinct from null. |
| USG-004 | `UsageTrackingTests.USG_004_RecordsFailure` | PASS | Provider exception propagates; failure and exception type recorded; no usage fabricated. |
| USG-005 | `UsageTrackingTests.USG_005_RecordsCancellation` | PASS | Cancellation propagates and status is `Cancelled`. |
| USG-006 | `UsageTrackingTests.USG_006_RecordsExecutionCorrelation` | PASS | Execution/assignment IDs recorded and context restored after scope. |
| USG-007 | `UsageTrackingTests.USG_007_RecordsRequestedModelOverride` | PASS | Call-level requested model wins over default. |
| USG-008 | `UsageTrackingTests.USG_008_RecordsEveryInvocationOnce` | PASS | Two calls yield two records, distinct request IDs, exactly two inner calls. |
| USG-009 | `StreamingUsageTrackingTests.USG_009_RecordsCompletedStream` | PASS | Two updates; final synthetic usage captured; streaming/completed marked. |
| USG-010 | `StreamingUsageTrackingTests.USG_010_RecordsAbandonedStream` | PASS | Consumer break produces one `Incomplete` record, without unobserved usage. |
| USG-011 | `StreamingUsageTrackingTests.USG_011_RecordsStreamingFailure` | PASS | Stream failure propagates and records failed streaming status. |
| USG-012 | `StreamingUsageTrackingTests.USG_012_RecordsStreamingCancellation` | PASS | Stream cancellation propagates and records cancelled streaming status. |
| USG-013 | `UsageExecutionContextTests.USG_013_RestoresNestedScope` | PASS | Nested assignment context restores parent then empty state. |
| USG-014 | `UsageExecutionContextTests.USG_014_ContextFlowsAcrossAwait` | PASS | AsyncLocal context flows over `Task.Yield` and restores afterward. |
| USG-015 | `UsageExecutionContextTests.USG_015_ConcurrentContextsRemainSeparate` | PASS | Concurrent async executions retain independent IDs. |
| USG-016 | `UsageRecorderTests.USG_016_FiltersByExecutionId` | PASS | All records, execution subsets, and empty unmatched query are correct. |
| USG-017 | `UsageRecorderTests.USG_017_ConcurrentRecordingPreservesRecords` | PASS | 1,000 concurrent appends preserved with 1,000 distinct request IDs. |
| USG-018 | `DelegationUsageIntegrationTests.USG_018_DelegationUsageIsCorrelated` | PASS | Three mocked model calls correlate to execution; CTO calls have no assignment ID, SRE maps to its assignment; token sums and invocation totals match. |

### Existing delegation regression cases (23)

All cases passed. Inventory consists of four `DelegationExecutionTests` (completion, ordering, previous-result propagation, and no-delegation); nine `DelegationValidationTests.ExecuteAsync_InvalidPlan_RejectsBeforeEmployees` theory cases (DEL-VAL-001 through -009); valid empty plan DEL-VAL-010; two DEL-REL-001 invalid-objective theory cases (empty and whitespace); and one each for DEL-REL-002 oversized objective, DEL-REL-003 employee failure, DEL-REL-004 stopping later assignments, DEL-REL-005 cancellation, DEL-REL-006 planning failure, DEL-REL-007 assessment failure, and DEL-REL-008 execution isolation. **Total: 4 + 9 + 1 + 2 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 = 23.**

Exact test names and run evidence are also serialized in `evaluation-results.json`.

## Architectural dependency assessment

Project references establish this direction:

- `Organization.Contracts`: no project references; owns usage DTO/status contracts.
- `Organization.Application`: references Contracts; defines `IUsageRecorder` and `IUsageExecutionContext`.
- `Organization.Infrastructure`: references Application and Contracts; implements in-memory recorder.
- `Agents.Runtime`: references Application and Contracts; implements execution context and decorator.
- `Agents.WebAPI`: composes Runtime, Application, Contracts, and Infrastructure.

This direction is appropriate for the inspected contracts/abstraction/implementation layering. Runtime's dependency on the `Organization.Application` abstractions is explicit; Infrastructure implements the app-facing recorder contract.

### Agent registration and coverage

`Program.cs` registers a raw unkeyed client with `AddChatClient(chatClient)` and creates keyed `UsageTrackingChatClient` wrappers for `CTO`, `SRE`, `SoftwareEngineer`, `QAEngineer`, and `writer`. The CTO `ChatClientAgent` explicitly resolves the keyed `IChatClient`, so that path is decorated. In `IncidentWorkflowAgents.cs`, SRE, SoftwareEngineer, and QAEngineer factories resolve unkeyed `IChatClient`, not their role-keyed wrappers. Their workflow calls therefore use the raw client and are untracked. `writer` has a keyed client registration, but no matching agent registration was found in the inspected source. The incident workflow contains the three worker agents plus CTO; calls to CTO are tracked, worker calls are not.

The Web API also registers/maps OpenAI Responses and Conversations integrations independently. The source does not route these surfaces through `UsageTrackingChatClient`, so these are additional untracked provider paths.

### Function invocation placement and duplicates

There is no explicit function-invocation middleware registration in the inspected code. For a `ChatClientAgent`, tool/function orchestration is above the agent's `IChatClient`; where the tracking decorator is actually supplied, it sits at the chat transport boundary and observes model requests, not function execution itself. Each model request in a tool loop should therefore be a separate record on the tracked client path. This relationship is not an integration test asserting tool-loop call counts.

No nested/double decorator was found on the wired CTO path: each keyed factory wraps one provider client once. The raw unkeyed registration is not decorated. USG-008 confirms one record per tested direct invocation; USG-018 confirms one record for each mock delegation chat invocation on the explicitly tracked test fixture. It does not prove that every production provider path is captured or that retries are deduplicated.

## Usage attribution and execution correlation

`TokenUsageRecord` captures generated request ID, optional execution and assignment IDs, configured agent/provider, requested model, response model, optional token counts (including cached input), start/completion times, duration, status, exception type, and streaming flag. It excludes prompts/completions and raw exception messages.

`DelegationService` opens one execution scope for the entire delegation; assignment execution nests a scope with an assignment ID. Consequently planning and final CTO assessment map to the execution but not an employee assignment, while delegated employee requests map to both. USG-018 verified this shape and aggregates against three synthetic responses. `AsyncLocal` nested-scope, await-flow, and concurrent isolation are covered by USG-013–015. The recorder's concurrent append behavior is covered by USG-017.

The incident workflow endpoint is invoked directly and does not establish such a scope, so that path lacks execution correlation. No cross-process or external workflow correlation is evidenced.

## Streaming and non-streaming behavior

Non-streaming requests use a unique request ID, read `ChatResponse.Usage` and `ModelId`, record completed/failed/cancelled status in `finally`, and leave absent usage null. Tests verify basic token values, model, missing/zero usage, failures, cancellation, and distinct request IDs.

Streaming records on iterator termination/disposal. It observes model IDs from updates, accumulates `UsageContent` details, records completed on normal end, incomplete if the consumer stops early, and failed/cancelled for errors. Mock tests verify completed usage, early abandonment without a final usage frame, stream failure, and cancellation. Provider-specific usage-frame behavior, mid-stream partial usage accuracy, and disposal-failure behavior are not tested.

## Sensitive-data review

The usage record stores operational metadata, not request/response text or credentials; only exception type is recorded. This reduces direct content leakage. Development-only `/test/usage` endpoints expose all records and execution-filtered records without visible endpoint authorization in the inspected code. Their metadata could reveal agent roles, model names, request timing, IDs, and usage. They were not invoked. In-memory process-local records have no demonstrated retention, access-control, or tenant-boundary guarantees.

## Financial expenditure and billing boundary

The test harness supplies Moq clients and synthetic token counts; it makes no provider request. No API was called, and this evaluation incurred **$0.00** in API expenditure. No actual provider usage or invoice/account charge was measured. Recorded mock usage demonstrates the data path only; it is not evidence of provider billing accuracy, complete usage capture, price calculation, quota/budget enforcement, or account-level billing. Do not treat unknown usage as zero for accounting; the contract correctly preserves unknown counts as null.

## Remaining deficiencies

1. SRE, SoftwareEngineer, and QAEngineer resolve unkeyed raw clients, bypassing tracking; the incident workflow thus lacks complete usage capture.
2. OpenAI Responses and Conversations integration paths are not wrapped by this decorator.
3. Direct workflow execution lacks execution/assignment correlation scope.
4. A recorder exception in the decorator's `finally` can replace a provider exception. Streaming enumerator disposal exceptions can likewise mask the original stream error.
5. Streaming accumulation assumes usage-frame addition semantics; repeated/cumulative provider usage updates could overcount and are not tested.
6. In-memory records are volatile and lack demonstrated durable, multi-instance, tenant-safe storage and provider invoice reconciliation.
7. Development usage endpoints expose operational usage metadata without visible authorization in the inspected mapping.
8. Plain `dotnet test` is not configured for the installed MTP/.NET SDK command mode, despite successful Visual Studio test execution.

## Final completion determination

**Evaluation: complete. Capability: partially verified; not production-ready.** The declared mock-level behavior is supported by a successful build and 41 passing deterministic tests. Production usage coverage, durability, sensitive-data controls, provider billing reconciliation, and failure-masking behavior remain deficient or unverified. **No budget-enforcement work was performed. Control is returned to the developer.**