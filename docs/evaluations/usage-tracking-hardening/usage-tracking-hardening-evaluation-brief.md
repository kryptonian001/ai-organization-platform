# USG-HARDEN-001 — Independent Usage Tracking Hardening Evaluation Brief

**Evaluation date:** 2026-12-05  
**Repository:** `kryptonian001/ai-organization-platform`  
**Scope:** Independent source inspection, full solution build, package/runtime inspection, and deterministic test execution. This brief is self-contained and distinguishes inspection evidence from executed assertions. No source, test, dependency, configuration, or architectural implementation was changed.

## Completion and overall determination

The evaluation is complete. The full solution builds successfully and all **72 executed deterministic test cases pass**. The requested inventory was 62 (21 new hardening + 41 existing regression); the actual expanded suite has 72 (31 hardening + the 41 legacy cases). Thus the entire legacy inventory is present and passing, and the hardening coverage exceeds the stated case count by ten. The discrepancy is reported rather than silently treating expected and actual inventories as equal.

The keyed usage decorator is connected to all four actual production agent factories found in source. The raw unkeyed chat client registration is absent. Synthetic tests support model-call tracking in a function tool loop, provider exception preservation, cancellation propagation, disposal precedence, and conservative streaming aggregation. The key unresolved runtime gap is that the development HTTP incident-workflow endpoint does not establish an execution correlation scope. DevUI is active in Development while its documented Responses/Conversations endpoints are disabled; no actual DevUI bypass was confirmed, but the path could not be established without a running host and is unverified.

**Final status:** Hardening implementation is substantially verified for the inspected chat-agent path, not a claim of complete provider usage capture or financial accounting. No defects were fixed. Control is returned to the developer.

## Authorization and evaluation boundary

- No live Web API listener was started and no live agent was invoked.
- Composition tests instantiate in-process `WebApplicationFactory` hosts. Model calls in tests use mocks/synthetic responses; no external provider request was made.
- External AI provider calls: **0**. Evaluation API expenditure: **$0.00**.
- No pricing, financial accounting, invoice reconciliation, or API budget-enforcement implementation was performed.

## Build and package versions

**Build evidence:** Visual Studio `run_build` for the full solution returned **Build successful**. Projects target `net10.0`.

**Environment:** .NET SDK `11.0.100`; MSBuild `18.12.2`; installed `Microsoft.NETCore.App` and `Microsoft.AspNetCore.App` runtime `10.0.15` (also .NET 11 runtime installed).

**Resolved relevant package versions** (from the test project and its transitive graph):

| Package | Resolved |
|---|---:|
| Microsoft.Agents.AI | 1.28.0 |
| Microsoft.Agents.AI.OpenAI | 1.28.0 |
| Microsoft.Agents.AI.Workflows | 1.28.0 |
| Microsoft.Agents.AI.DevUI | 1.13.0-preview.260703.1 |
| Microsoft.Agents.AI.Hosting | 1.13.0-preview.260703.1 |
| Microsoft.Agents.AI.Hosting.OpenAI | 1.13.0-alpha.260703.1 |
| Microsoft.Extensions.AI.Abstractions | 11.0.1 |
| Microsoft.Extensions.AI (transitive) | 10.11.0 |
| OpenAI (transitive) | 2.14.0 |
| Microsoft.NET.Test.Sdk | 18.12.0 |
| Microsoft.Testing.Platform (transitive) | 2.5.3 |
| xunit.v3 | 4.0.4 |
| xunit.runner.visualstudio | 4.0.2 |
| Moq | 4.21.0 |
| Microsoft.AspNetCore.Mvc.Testing | 10.0.0 |
| OpenTelemetry.Api | 1.21.0 |
| coverlet.collector | 10.1.1 |

## CLI test runner and actual inventory

`global.json` selects SDK `11.0.100` and `Microsoft.Testing.Platform`. The valid MTP command

```text
dotnet test tests\AgentEvaluationTests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-restore --output normal
```

completed successfully:

| Inventory | Expected | Actual | Result |
|---|---:|---:|---|
| New hardening cases | 21 | 31 | All actual cases passed; 10 above expected |
| Existing/regression cases | 41 | 41 | All passed |
| **Total executed** | **62** | **72** | **72 passed, 0 failed, 0 skipped** |

`dotnet test ... --list-tests` displayed 64 entries. The nine-row `DEL-VAL-001..009` `MemberData` theory was listed as one method entry but executed as nine individual cases, accounting for the eight-case difference between listing and execution. This does not account for the difference against the requested 62; that is the additional ten expanded hardening cases.

A first command attempt used VSTest-only `--logger` syntax, which MTP rejected before running tests (0 tests). It was retried with MTP-supported `--output normal`; the complete run then passed. This demonstrates that the configured CLI runner works with its native options.

## Individual hardening test results (31 executed cases)

Every row below passed in the full MTP execution. Parameterized entries list each executed data row.

| Test | Executed cases / parameters | Result |
|---|---|---|
| `ApplicationCompositionTests.USGH_001_RoleClientIsTracked` | CTO; SRE; SoftwareEngineer; QAEngineer; writer (5) | PASS |
| `ApplicationCompositionTests.USGH_002_NoRawDefaultClientExists` | Unkeyed `IChatClient` is absent (1) | PASS |
| `ApplicationCompositionTests.USGH_003_UnknownRoleCannotResolveClient` | Unauthorized keyed role (1) | PASS |
| `ApplicationCompositionTests.USGH_004_EachRoleHasOneClientRegistration` | CTO; SRE; SoftwareEngineer; QAEngineer; writer (5) | PASS |
| `ApplicationCompositionTests.USGH_005_ContextUsesSameInstance` | Interface and concrete service identity (1) | PASS |
| `ApplicationCompositionTests.USGH_006_MissingConfigurationFailsStartup` | Missing `OpenAI:Model`; missing `OpenAI:ApiKey` (2) | PASS |
| `WorkflowUsageTests.USGH_006_ActualAgentRecordsUsage` | CTO; SRE; SoftwareEngineer; QAEngineer (4) | PASS |
| `WorkflowUsageTests.USGH_007_WorkflowUsageIsCorrelated` | Four-agent workflow with explicit execution scope (1) | PASS |
| `FunctionInvocationUsageTests.USGH_008_RecordsEveryToolLoopModelCall` | One tool, two model rounds and two usage records (1) | PASS |
| `UsageExceptionTests.USGH_009_PreservesProviderException` | Same provider exception survives recorder failure (1) | PASS |
| `UsageExceptionTests.USGH_010_ReportsAccountingFailure` | Completed provider response + recorder failure reports `UsageRecordingException` (1) | PASS |
| `UsageExceptionTests.USGH_011_PreservesCancellation` | Cancellation remains `OperationCanceledException` when recorder fails (1) | PASS |
| `UsageExceptionTests.USGH_012_PreservesStreamException` | Original stream exception wins over disposal and recorder failures (1) | PASS |
| `StreamingUsageAccumulatorTests.USGH_013_AggregatesUsingConfiguredPolicy` | Incremental; Cumulative; SingleReportOnly (3) | PASS |
| `StreamingUsageTrackingTests.MultipleReports_DefaultModeWarnsAndLeavesUsageUnknown` | Multiple usage frames in default mode; null counts and warning (1) | PASS |
| `StreamingUsageTrackingTests.MultipleReports_UseSelectedAggregationMode` | Incremental; Cumulative (2) | PASS |
| **Total** | **31** | **31 PASS** |

## Existing regression results (41 executed cases)

The existing set is 18 earlier usage tests plus 23 delegation regression cases. All were included in the 72-case run and passed.

**Existing usage cases (18):**

| Case | Assertion focus | Result |
|---|---|---|
| USG-001 | Reported counts, model/provider/agent attribution and status | PASS |
| USG-002 | Missing usage remains null/unknown | PASS |
| USG-003 | Reported zeros remain known zeros | PASS |
| USG-004 | Provider failure status and propagation | PASS |
| USG-005 | Cancellation status and propagation | PASS |
| USG-006 | Execution/assignment correlation and scope restoration | PASS |
| USG-007 | Per-request model override | PASS |
| USG-008 | One record per direct invocation; unique request IDs | PASS |
| USG-009 | Completed streaming response and usage | PASS |
| USG-010 | Abandoned stream marked incomplete | PASS |
| USG-011 | Streaming failure status | PASS |
| USG-012 | Streaming cancellation status | PASS |
| USG-013 | Nested execution-context scope restoration | PASS |
| USG-014 | Context propagation across `await` | PASS |
| USG-015 | Concurrent context isolation | PASS |
| USG-016 | Recorder filtering by execution ID | PASS |
| USG-017 | 1,000 concurrent records retained with unique request IDs | PASS |
| USG-018 | Delegation usage correlated with synthetic execution/assignment IDs | PASS |

**Existing delegation cases (23):**

| Case(s) | Regression behavior | Count | Result |
|---|---|---:|---|
| DEL_EXEC-001..004 | Completes assignments; preserves order and prior results; no-delegation path | 4 | PASS |
| DEL_VAL-001..009 | Nine invalid-plan cases rejected before employee invocation | 9 | PASS |
| DEL_VAL-010 | Valid empty plan accepted | 1 | PASS |
| DEL_REL-001 | Empty and whitespace objective rejection | 2 | PASS |
| DEL_REL-002 | Oversized objective rejection | 1 | PASS |
| DEL_REL-003 | Employee failure recorded | 1 | PASS |
| DEL_REL-004 | Failure stops later assignments | 1 | PASS |
| DEL_REL-005 | Cancellation stops execution | 1 | PASS |
| DEL_REL-006 | Planning failure stops execution | 1 | PASS |
| DEL_REL-007 | Assessment failure propagates | 1 | PASS |
| DEL_REL-008 | Executions remain independent | 1 | PASS |
| **Total** |  | **23** | **23 PASS** |

## Project layout and dependency direction

**Source inspection:** The solution is `src\AIOrganizationPlatform.slnx`, groups agent projects under `src\Agents` and organization projects under `src\Organization`, with the test project in `tests\AgentEvaluationTests\AgentEvaluationTests`. Project references are:

- `Organization.Contracts`: no project references; usage record/status contracts live here.
- `Organization.Application`: references Contracts; defines recorder/context abstractions and delegation behavior.
- `Organization.Infrastructure`: references Application and Contracts; implements `InMemoryUsageRecorder`.
- `Agents.Runtime`: references Application and Contracts; implements execution context and chat-client decorator.
- `Agents.WebAPI`: composes Runtime, Application, Contracts, and Infrastructure.
- No reverse or cyclic project reference was found in the inspected project files.

## Central registration and actual agent factory coverage

**Source inspection:** `src\Agents.WebAPI\Program.cs:29-62` has one keyed registration loop for CTO, SRE, SoftwareEngineer, QAEngineer, and writer. For each key, it constructs OpenAI `ChatClient`, adapts it to `IChatClient`, and immediately returns `UsageTrackingChatClient`. There is no active unkeyed `IChatClient` registration. The legacy direct client snippet is commented out.

**Actual factories inspected:**

- CTO: `ExecutiveAgentExtensions.cs:13-15` resolves keyed `IChatClient` using its role key.
- SRE, QAEngineer, SoftwareEngineer: `IncidentWorkflowAgents.cs:11-42` each resolve keyed `IChatClient` by agent name.
- `IncidentInvestigationWorkflow.cs:11-31` composes SRE, SoftwareEngineer, QAEngineer, then CTO.
- A `writer` keyed tracked client is registered, but no matching writer agent factory was found.

**Executed assertion evidence:** `ApplicationCompositionTests` validates all five keyed clients are decorators, each has exactly one registration, no raw default exists, unknown roles fail resolution, and the interface/concrete context services are the same instance. `WorkflowUsageTests.USGH_006` uses the actual production agent factory extension methods with synthetic keyed clients and confirms each of the four agent factories emits a usage record. This proves factory/decorator wiring under the test composition; it does not call the external provider.

## Provider construction, invocation and bypass assessment

**Source inspection:** The only active provider chat-client construction found in application source is `new ChatClient(...).AsIChatClient()` inside the centralized keyed factory. The constructed client is immediately decorated. Search found no active `AddChatClient`/unkeyed registration, other direct `ChatClient`/`OpenAIClient` construction, or direct provider request invocation outside `UsageTrackingChatClient`.

`AddOpenAIResponses`, `AddOpenAIConversations`, `MapOpenAIResponses`, and `MapOpenAIConversations` are commented out in `Program.cs:72-74,95-97`; these untracked endpoint integrations are disabled. DevUI registration/mapping is active only in Development (`Program.cs:76-80,341-343`). The Web API README describes DevUI as using Responses/Conversations, which are disabled. Since no live DevUI request was permitted, source inspection cannot establish whether the in-process UI uses registered tracked agents, fails without those endpoints, or has another route. No active raw provider bypass was confirmed, but DevUI remains an unverified surface.

The development `/test/cto/delegate` endpoint delegates to `DelegationService`, which establishes correlation. The development `/test/workflows/incident` handler invokes a registered tracked workflow agent directly but does not establish an execution context. This is a correlation gap, not an unwrapped chat client path.

## Workflow execution correlation and context identity

**Source inspection:** `DelegationService.ExecuteAsync` opens an execution scope at lines 48-52; assignment handling establishes nested assignment context. `UsageExecutionContext` uses `AsyncLocal` state and restores prior state on scope disposal. `Program.cs:82-89` registers one singleton concrete context and resolves `IUsageExecutionContext` from that same singleton.

**Executed assertions:** existing USG-013..015 cover nesting, async flow, and concurrent isolation; `ApplicationCompositionTests.USGH_005` asserts reference identity. `USGH_007` executes all four workflow agents with an explicitly opened scope and asserts four records share its execution ID, with expected role order, null assignment IDs, and synthetic usage. This does not validate the actual `/test/workflows/incident` HTTP handler, which has no scope.

## Function invocation accounting

**Executed assertion:** `FunctionInvocationUsageTests.USGH_008` uses a real `ChatClientAgent` with a synthetic tool and mock `IChatClient`. First model response requests the tool; the tool executes once; the second model call receives a function result and returns a final response. Assertions require exactly two model requests, one tool invocation, two usage records with unique IDs, and 320 total synthetic tokens. This supports one record per model round in that mock tool loop. It does not show that a tool invocation itself consumes provider tokens, that retries are deduplicated, or that a live provider's behavior is identical.

## Provider exception, cancellation and streaming exception precedence

**Executed assertions:**

- `USGH_009` uses a failing recorder and provider timeout; `Assert.Same` confirms the original provider exception instance is rethrown.
- `USGH_010` confirms that a successful provider response whose recording fails produces `UsageRecordingException` rather than silently claiming recording succeeded.
- `USGH_011` confirms provider cancellation remains an `OperationCanceledException` despite recorder failure.
- `USGH_012` makes stream enumeration fail and disposal fail, while recording also fails; it asserts the original stream exception instance is preserved and disposal is attempted once.

Source in `UsageTrackingChatClient` logs recording failure, throws `UsageRecordingException` after successful/incomplete completion, and does not replace an already-propagating provider failure/cancellation. In streaming cleanup, disposal failure is logged and suppressed when a primary provider exception already exists. The test verifies this precedence for the synthetic enumerator.

## Streaming aggregation and unknown usage

**Source inspection:** `StreamingUsageAccumulator` supports Incremental (sum), Cumulative (replace with latest report), and SingleReportOnly (unknown after a second report). `UsageTrackingChatClient` defaults to SingleReportOnly, logs a warning on ambiguity, and records null counts rather than fabricating zeros.

**Executed assertions:** `USGH_013` checks totals of 270 for Incremental, 150 for Cumulative, and null/ambiguous for SingleReportOnly given two synthetic reports. Stream tracking tests verify one report can be recorded, multiple reports in default mode remain unknown and log a warning, and multiple supplied reports follow explicitly selected Incremental/Cumulative policies. These mock semantics do not prove OpenAI or other provider stream-frame semantics; no provider call was made.

## Remaining deficiencies and severity

| Severity | Finding |
|---|---|
| Medium | `/test/workflows/incident` lacks an execution/assignment scope; records from this path will be uncorrelated. |
| Medium | DevUI behavior remains unverified because its route is active in Development but documented Responses/Conversations endpoints are disabled. No bypass was confirmed. |
| Medium | Recorder is process-local/in-memory; no restart durability or multi-instance aggregation. |
| Low | Expected test inventory (62) differs from executed inventory (72); all cases pass. |
| Low | Provider-specific streaming-frame semantics, usage completeness, and billing accuracy are not evidenced by mocks. |
| Low | `writer` is a tracked keyed client without a matching actual agent factory. |

No active raw unkeyed chat-client bypass was found in inspected application source. Detailed deficiency statements are in `identified-deficiencies.md`.

## External expenditure and completion

The executed suite used mocked clients and synthetic token usage. The in-process composition host did not make a provider request. **External API expenditure: $0.00.** Recorded token usage is not provider billing evidence and does not establish invoice reconciliation, financial budget enforcement, or usage completeness. No pricing, financial accounting, or API budget enforcement was implemented.

**Completion determination:** The requested evaluation and documentation are complete. Full solution build passed; 72 deterministic cases passed, including all 41 existing cases. The expected 62-case inventory was not met and is explicitly recorded. No application/test defect was changed. Control is returned to the developer.