# FIN-BOUND-002B — Independent Implementation Evaluation

**Evaluation date:** 2026-12-10  
**Branch / HEAD:** `feature/fin-bound-002` / `f0250491a3afee7ef4457aa3073949bd88319872`  
**Final determination:** **Partial — implementation and deterministic checks pass, but one actual-composition usage-record assertion remains unverified. Return to the developer before closure.**

## Executive result

| Question | Result |
|---|---|
| Approved output policy and application composition | **Passed by source inspection and deterministic tests.** Host maximum is 2048; missing limits default to it, positive lower limits survive, and zero/negative/excessive values are rejected. |
| Serialized OpenAI requests | **Passed through synthetic HTTP transport.** The installed SDK/adapter serializes model, tier, reasoning effort and output limit for nonstreaming, streaming, lower limits, structured output, tool loops, workflows and each registered role. No live provider enforcement is claimed. |
| SDK retries | **Passed for SDK retry policy.** Factory constructs per-client OpenAI options with `ClientRetryPolicy(0)` before `ChatClient`; synthetic 500/503 responses produce one handler send. A host replacement configured with `ClientRetryPolicy(3)` still produces one send through the composed factory. |
| Application failed-usage recording | **Partial.** The actual composed 500/503 tests assert provider exceptions and one synthetic send, but do not assert the failed usage records. The outer usage client records from `finally`, and separate tests cover failed-call recording; an actual-composition assertion is absent. See deficiency F002B-01. |
| Build and deterministic suite | **Passed.** Full solution build: 0 warnings, 0 errors. AgentEvaluationTests: 354 passed, 0 failed, 0 skipped. |
| Baseline preservation | **Passed by named comparison.** 310/310 FIN-BOUND-001 execution names are present; 44 new BND2B executions yield 354 total. |
| Live provider behavior / billing | **Unverified by design.** No external provider requests were made; API expenditure is $0.00. Synthetic serialization cannot prove service-side enforcement or billing. |

## Repository and baseline

- Current branch: `feature/fin-bound-002`.
- HEAD: `f0250491a3afee7ef4457aa3073949bd88319872`.
- The working tree was already dirty at evaluation start. The evaluation did not modify source, tests, dependencies or application configuration. It added only evidence files under this directory. The pre-existing modified/added paths are listed below.
- FIN-BOUND-001 `fin-bound-001.trx` contains 310 unique test executions, all passed. Current `fin-bound-002b.trx` contains 354 unique executions, all passed. Exact name reconciliation: 310 preserved, 0 missing, 44 new, and all 44 new names are BND2B executions.
- The planned increment of 44 and total of 354 match exactly.

### Discovery versus execution

MTP `--list-tests text` reports 346 entries; execution/TRX reports 354 data rows. The difference is explained by `tests/AgentEvaluationTests/Delegation/DelegationValidationTests.cs:9-109,111-117`: `InvalidPlans()` yields nine rows and `[MemberData(nameof(InvalidPlans))]` at lines 111-112. MTP's list represents that data-driven method once without parameters, while execution expands it to nine cases. This is a net difference of eight. FIN-BOUND-001 shows the same 302-versus-310 pattern for the same nine-row theory. Discovery and execution inventories are both retained rather than treating the counts as interchangeable.

Evidence files: `discovered-tests.txt`, `executed-tests.txt`, `baseline-named-tests.txt`, `new-test-executions.txt`, `missing-baseline-tests.txt`, `regression-reconciliation.txt`, and test result reports under `test-results/`.

## Environment, packages and dependency direction

- .NET SDK installed: 11.0.101; `global.json` requests 11.0.100 with `latestPatch` roll-forward; target framework is net10.0.
- Production WebAPI/AI.OpenAI resolved: `OpenAI` 2.14.0, `Microsoft.Extensions.AI.OpenAI` 10.11.0, `Microsoft.Extensions.AI.Abstractions` 11.0.1, `System.ClientModel` 1.15.0. Agent Framework packages resolve to 1.28.0; hosting/DevUI to 1.13.0-preview.260703.1.
- AgentEvaluationTests dependency graph resolves `System.ClientModel` 1.16.0 (test graph unification); OpenAI remains 2.14.0 and M.E.AI.OpenAI 10.11.0. Thus synthetic test execution uses a different System.ClientModel patch/minor than the standalone WebAPI restore graph. Factory source is compiled against its project graph; this difference is recorded as a test/runtime graph limitation, not a package change made by this evaluation.
- No package version was changed by this evaluation. Full package lists and references are in `packages-*.txt` and `references-*.txt`; `dependency-graph.txt` contains the source project-reference graph.
- `Organization.Application.csproj` references only `Organization.Contracts.csproj` and contains no OpenAI SDK package. `AI.OpenAI.csproj` references `Organization.Contracts.csproj` and owns the OpenAI packages. WebAPI composes Application, Contracts, Infrastructure, Runtime and the AI adapter. The project graph is acyclic.

## Output policy evaluation

`src/AI.OpenAI/Middleware/OutputTokenLimitPolicy.cs:3-43` defines a sealed policy with a get-only `MaximumOutputTokens`; its constructor rejects nonpositive host values at lines 7-12. `Resolve` returns the configured maximum for null at lines 15-20, rejects caller values <=0 at lines 22-30, rejects values greater than the host maximum at lines 32-39, and returns all allowed positive values unchanged at line 41. It has no provider SDK imports or provider-specific types, and no mutable request state. Concurrent behavior is covered by `BND2B_008_ConcurrentRequestsAreIndependent`; 2,048 independent values are resolved without changing the shared maximum.

The type is physically located in the `AI.OpenAI` adapter assembly/namespace even though its implementation is provider-neutral. `src/Organization.Application/Services/Financial/OutputTokenLimitPolicy.cs` is a pre-existing, untracked, zero-byte file and contains no policy declaration. This is a low-severity ownership/cleanup ambiguity, not an OpenAI dependency in the policy implementation; no change was made.

`src/Agents.WebAPI/Program.cs:125` registers `new OutputTokenLimitPolicy(maximumOutputTokens: 2048)` as a singleton. `tests/AgentEvaluationTests/Financial/FinancialCompositionTests.cs:215-232` resolves the policy through `FinancialWebApplicationFactory` (a `WebApplicationFactory<Program>`), checks 2048, and checks reference identity on a second resolution. The value comes from host composition, not caller `ChatOptions` or agent input.

BND2B-001 through -009 cover the exposed maximum, default, positive lower/equal values, over-limit, zero/negative, invalid host maximum, policy non-mutation, concurrency and provider-neutral behavior. All executions passed.

## Provider decorator and serialized requests

`src/AI.OpenAI/OpenAIProcessingTierChatClient.cs`:

```csharp
// lines 17-28: required policy dependency
public OpenAIProcessingTierChatClient(
    IChatClient innerClient,
    string configuredModel,
    OutputTokenLimitPolicy outputTokenLimitPolicy)
    : base(innerClient)
```

```csharp
// lines 95-128: clone, authorize model/native options, then resolve and assign limit
var options = original?.Clone() ?? new ChatOptions();
// model mismatch is rejected; configured model is then assigned
if (options.RawRepresentationFactory is not null)
    throw new InvalidOperationException(...);
var effectiveMaximumOutputTokens =
    _outputTokenLimitPolicy.Resolve(options.MaxOutputTokens);
options.MaxOutputTokens = effectiveMaximumOutputTokens;
options.RawRepresentationFactory = _ =>
    CreateNativeOptions(effectiveMaximumOutputTokens);
```

The native factory at lines 134-149 explicitly sets `ChatCompletionOptions.MaxOutputTokenCount` to the same effective value, `ServiceTier = ChatServiceTier.Default`, and `reasoning_effort=none`. Streaming and nonstreaming both call the same `ConfigureOptions` at lines 37-39 and 68-72. The method propagates exceptions and cancellation; it does not swallow failures. Existing response/streaming processing-tier metadata remains handled at lines 41-58 and 74-90.

`tests/AgentEvaluationTests/Usage/OpenAIProcessingTierTests.cs:32-44` parses the captured JSON and asserts `model=gpt-6-luna`, `service_tier=default`, `reasoning_effort=none`, `max_completion_tokens`, and the stream flag when expected. The actual application synthetic tests assert this across all four role theory cases (ProcessingTierCompositionIntegrationTests.cs:65-85), lower 512 in nonstreaming and streaming (lines 87-104, 190-212), streaming omitted limit 2048 (lines 300-318), structured output (lines 137-150), every function-loop request (lines 152-171), and every workflow request (lines 320-338). Over-limit requests at 2049 are rejected before the handler captures a request (lines 174-188, 214-233). BND2B-010 through -012 additionally assert native options, preservation of caller options, and that rejected invalid limits do not call the mocked inner client.

Evidence is synthetic serialized output from installed SDK/adapter packages. It is not proof that OpenAI live service accepts, applies, or bills according to the requested maximum.

## Retry policy and actual application composition

`src/AI.OpenAI/OpenAIServiceCollectionExtensions.cs:53-77` resolves registered host options and constructs a fresh `OpenAIClientOptions`, copying endpoint, organization/project IDs, user-agent ID, logging settings, transport, timeout and tracing. It deliberately sets `RetryPolicy = new ClientRetryPolicy(0)` at line 65 before constructing `new ChatClient(...)` at lines 73-77. The shared registered options are not mutated after pipeline creation. Exactly one native SDK `ChatClient` is built per keyed provider client and immediately adapted/wrapped; no alternate untracked provider client is added.

`BND2B_013` tests retryable statuses 408, 429, 500, 502, 503 and 504 with a direct SDK client explicitly configured for zero retries; each gives one send. `BND2B_014` tests streaming 503 likewise. These direct SDK tests alone would not prove application enforcement. `BND2B_023_ApplicationClientOverridesRetryEnabledHostOptions` uses the real `Program` composition via the existing factory, replaces test-host options with the specifically required `new ClientRetryPolicy(3)`, returns retryable 500 responses, calls the actual keyed SRE `IChatClient`, observes the provider exception, and asserts one handler request. `BND2B_020` and `BND2B_021` similarly verify actual composed nonstreaming HTTP 500 and streaming HTTP 503 each produce one synthetic send and an observable `ClientResultException`.

`Program.cs:28-45,47-67` registers CTO, SRE, SoftwareEngineer and QAEngineer through the common provider factory and usage-tracking wrapper. BND2B-022 resolves all four from one actual application instance; BND2B-015 verifies the actual app policy singleton. Existing keyed-role serialized tests run a request for each of the four roles.

### Attempt-count boundary

The evidence proves **one System.ClientModel SDK retry-layer send per invocation against the configured synthetic handler** for the exercised statuses and selected application paths. It does not prove a global provider-request or cost bound. Transport-internal retries, HTTP redirects, proxies, caller-supplied transport implementations, provider-side execution after a lost response, framework tool/function loops, sequential workflows, and provider billing semantics are separate. No execution-wide call budget or atomic budget/reservation was added or claimed. A handler send count is not a verified billing count.

## Architecture, security and financial scope

- Clean Architecture direction passes: Application is provider-independent and references Contracts; the adapter owns OpenAI packages and references Contracts; WebAPI composes them; no project cycle was found. No new package, persistence layer, middleware layer or provider bypass was introduced by this evaluation.
- Existing bypasses remain outside this change: adapter/native service discovery (`IChatClient.GetService`), raw SDK/raw-body requests, replaceable host transport/options, mutable/lazy request content and request mutation after wrapper-level validation, plus unsupported hosted tools/modalities or billing features. The tier wrapper rejects caller `RawRepresentationFactory`, but this is not complete mediation of every route. These remain documented in `docs/evaluations/fin-bound-002a/request-bypass-assessment.md`; FIN-BOUND-002B does not resolve them.
- Production `Program.cs` registers the pure `IRequestCostBoundCalculator`, but no active `RequestCostBoundPolicy`, `BillingCoverageVerified=true`, production admission policy or spend reservation is present. `MaximumSupportedInputTokens=272000` in appsettings remains pricing-catalog metadata, not a new or enforced input bound. No atomic budget enforcement, automatic refund, execution-wide limit or spend authorization was added. Existing incomplete billing coverage remains unverified; this evaluation does not change it.
- No external AI provider request was made. External provider requests: **0**. API expenditure: **$0.00**.

## Build and test evidence

- Build: `dotnet build src\AIOrganizationPlatform.slnx --no-restore --nologo --verbosity minimal` — succeeded, 0 warnings, 0 errors. See `build.log`.
- Discovery: `dotnet test tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-build --list-tests text --output Normal --no-ansi --no-progress` — 346 MTP list entries. See `discovered-tests.txt`.
- Full execution: `dotnet test tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-build --output Normal --no-ansi --no-progress --results-directory docs\evaluations\fin-bound-002b\test-results --report-xunit-trx --report-xunit-trx-filename fin-bound-002b.trx --report-xunit-junit --report-xunit-junit-filename fin-bound-002b.junit.xml --report-xunit-ctrf --report-xunit-ctrf-filename fin-bound-002b.ctrf.json --show-slowest-tests 5` — 354 total, 354 passed, 0 failed, 0 skipped; runner wall duration 1.878 seconds. See `test-run.log` and `test-results/`.
- New BND2B execution count: 44, all passed. Exact expanded names are in `new-test-executions.txt`.
- Baseline preservation: 310 passed executions in FIN-BOUND-001; 310 named identities retained; zero missing; 44 added.

## Current worktree inventory (pre-existing at evaluation start)

Modified tracked files:

- `src/AI.OpenAI/AI.OpenAI.csproj`
- `src/AI.OpenAI/OpenAIProcessingTierChatClient.cs`
- `src/AI.OpenAI/OpenAIServiceCollectionExtensions.cs`
- `src/Agents.WebAPI/Program.cs`
- `tests/AgentEvaluationTests/Architecture/ProviderCompositionArchitectureTests.cs`
- `tests/AgentEvaluationTests/Financial/FinancialCompositionTests.cs`
- `tests/AgentEvaluationTests/Infrastructure/CheckedInPricingWebApplicationFactory.cs`
- `tests/AgentEvaluationTests/Infrastructure/SyntheticIntegrationTestHost.cs`
- `tests/AgentEvaluationTests/Infrastructure/SyntheticOpenAIResponseHandler.cs`
- `tests/AgentEvaluationTests/Usage/OpenAIProcessingTierTests.cs`
- `tests/AgentEvaluationTests/Usage/ProcessingTierCompositionIntegrationTests.cs`

Pre-existing untracked paths included the eight FIN-BOUND-002A documents, `src/AI.OpenAI/Middleware/OutputTokenLimitPolicy.cs`, the zero-byte `src/Organization.Application/Services/Financial/OutputTokenLimitPolicy.cs`, and three BND2B test files (`OpenAIRetryPolicyTests.cs`, `OutputTokenEnforcementTests.cs`, `OutputTokenLimitPolicyTests.cs`). This evaluation added only files under `docs/evaluations/fin-bound-002b/`; no source/test/config/package file was edited.

## Final determination

The approved **output-token cap and SDK automatic-retry controls** are implemented and pass deterministic local verification; all 354 executions pass and the 310 named regression baseline is preserved. Synthetic serialization is strong evidence for request construction and selected handler sends, not live provider enforcement, billing, or total workflow spend.

**Not every requested verification item is directly evidenced:** actual-composition HTTP failure tests do not assert the corresponding failed usage records. Source inspection of `UsageTrackingChatClient` and separate failed-invocation tests support the behavior, but the application failure integration test does not make that outcome an assertion. This is recorded as F002B-01 and makes the independent closure decision **Partial / return to developer**. No remediation was implemented, consistent with the evaluation restrictions.
