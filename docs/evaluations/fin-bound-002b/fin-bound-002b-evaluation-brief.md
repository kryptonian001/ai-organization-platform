# FIN-BOUND-002B — Self-contained evaluation brief

**Evaluation date:** 2026-12-10  
**Repository:** `kryptonian001/ai-organization-platform`  
**Branch / HEAD:** `feature/fin-bound-002` / `f0250491a3afee7ef4457aa3073949bd88319872`  
**Determination:** **PARTIAL — return control to the developer.** Core output-cap and SDK retry controls pass source review, build and synthetic tests. One requested actual-application failed-usage-record assertion is missing, so not every acceptance criterion is evidenced as passed. No remediation was performed.

## Scope and restrictions observed

This was an independent, read-only evaluation of FIN-BOUND-002B with evidence creation only under `docs/evaluations/fin-bound-002b/`. No production source, existing tests, dependencies or application configuration were edited for the evaluation; no commit or push was made; no live provider request was attempted. Synthetic local HTTP transport and deterministic tests were used. **External provider requests: 0. API expenditure: $0.00.**

Approved scope evaluated: OpenAI `gpt-6-luna`, Standard tier, host maximum output 2048, caller may select positive limits at or below 2048, absent limits default to 2048, invalid limits rejected, and automatic SDK retries set to zero (one configured SDK attempt per invocation). This does not approve any live spending or claim a total workflow/provider/billing bound.

The repository was dirty at evaluation start. Pre-existing changed and untracked paths, including FIN-BOUND-002 implementation and tests, are enumerated in `evaluation-report.md` under “Current worktree inventory.” An empty untracked `src/Organization.Application/Services/Financial/OutputTokenLimitPolicy.cs` was present; it is not the policy implementation and was not changed. All generated evaluation evidence is scoped to this directory.

## Evidence and determination by requirement

| Requirement | Result | Evidence type and qualification |
|---|---|---|
| Immutable maximum, positive constructor maximum, defaulting, valid lower/equal values, and rejection of excessive/zero/negative limits | **Passed** | Source inspection and BND2B-001–009 deterministic tests. Shared policy has no per-request mutable state. |
| Host maximum is 2048 and policy is singleton in actual application composition | **Passed** | Actual `Program.cs` source and `FinancialCompositionTests` resolving the policy from `WebApplicationFactory<Program>`, including singleton identity. |
| Required policy dependency and retained model/tier/reasoning/native-option controls | **Passed** | Provider decorator source, unit regression tests BND2B-010–012, and parsed serialized request JSON from synthetic SDK transport. |
| Actual composed nonstreaming and streaming serialization; lower, omitted and invalid caller limits | **Passed** | Tests BND2B-016–019 and BND2B-024; captured JSON assertions for 512/2048 and zero sends on rejected 2049 requests. |
| Structured output, function-call loop, sequential workflow, and all employee roles | **Passed** | Synthetic application integration tests; every captured request in loops/workflows is asserted. The four registered roles are CTO, SRE, SoftwareEngineer and QAEngineer. |
| Zero SDK retries enforced by actual provider factory, even when test-host options request `ClientRetryPolicy(3)` | **Passed for SDK retry behavior** | Factory source sets zero before constructing the native client; BND2B-023 exercises actual application composition with retry-enabled replacement options and observes one synthetic handler send. This is not a bound on all network/provider attempts. |
| Actual composed HTTP 500/503 error propagation and one handler send | **Passed** | BND2B-020 and BND2B-021 assert provider exceptions and exactly one synthetic handler request. |
| Actual-composition failed-usage records after those HTTP errors | **Partial — acceptance evidence gap** | BND2B-020/021 do not inspect the recorder after the failure. Usage tracking implementation and separate failed-call tests support expected behavior but do not replace the missing application-level assertion. See F002B-01 below. |
| Live provider enforcement, provider-side execution semantics and billing | **Unverified by design** | No live provider request was permitted or made. Serialized request and handler send evidence does not establish service-side enforcement or charges. |
| Architecture, dependency direction, and no new provider bypass | **Passed within reviewed scope** | Project reference/package graph inspection; no evaluation changes to implementation. Pre-existing bypasses and billing limitations remain unresolved (see below). |

## Source evidence and excerpts

Paths and line references below are repository-relative and refer to the current evaluated tree.

### Output policy

`src/AI.OpenAI/Middleware/OutputTokenLimitPolicy.cs:3-43`:

```csharp
public sealed class OutputTokenLimitPolicy
{
    public int MaximumOutputTokens { get; }

    public OutputTokenLimitPolicy(int maximumOutputTokens)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(
            maximumOutputTokens);
        MaximumOutputTokens = maximumOutputTokens;
    }

    public int Resolve(int? requestedMaximumOutputTokens)
    {
        if (requestedMaximumOutputTokens is null)
        {
            return MaximumOutputTokens;
        }
        // Reject nonpositive and values over MaximumOutputTokens;
        // otherwise return the requested value unchanged.
    }
}
```

The omitted middle of `Resolve` explicitly throws `ArgumentOutOfRangeException` when the caller value is `<= 0` or greater than the immutable maximum (lines 22-39); allowed positive values return unchanged (line 41). The policy contains no provider SDK references or mutable request-specific fields. BND2B-008 verifies independent concurrent resolutions.

`src/Agents.WebAPI/Program.cs:125` registers `new OutputTokenLimitPolicy(maximumOutputTokens: 2048)` as a singleton. `tests/AgentEvaluationTests/Financial/FinancialCompositionTests.cs:215-232` verifies this using actual application composition, including the resolved value and singleton identity.

### Decorator and request construction

`src/AI.OpenAI/OpenAIProcessingTierChatClient.cs:17-29` requires the policy in the decorator constructor. Lines 37-39 and 68-72 call the same `ConfigureOptions` for nonstreaming and streaming. Lines 94-128 clone caller `ChatOptions`, preserve approved-model enforcement, reject caller `RawRepresentationFactory`, resolve the effective output limit, assign `ChatOptions.MaxOutputTokens`, and install the controlled native-options factory. Native SDK options at lines 134-149 set the same `MaxOutputTokenCount`, Standard service tier and `reasoning_effort=none`:

```csharp
var effectiveMaximumOutputTokens =
    _outputTokenLimitPolicy.Resolve(options.MaxOutputTokens);
options.MaxOutputTokens = effectiveMaximumOutputTokens;
options.RawRepresentationFactory = _ =>
    CreateNativeOptions(effectiveMaximumOutputTokens);
```

```csharp
var options = new ChatCompletionOptions
{
    ServiceTier = ChatServiceTier.Default,
    MaxOutputTokenCount = maximumOutputTokens
};
options.Patch.Set("$.reasoning_effort"u8, "none");
```

The actual serialized JSON is parsed/asserted by `tests/AgentEvaluationTests/Usage/OpenAIProcessingTierTests.cs:32-44` and actual-composition tests, not inferred solely from `ChatOptions`. Coverage checks model `gpt-6-luna`, `service_tier=default`, `reasoning_effort=none`, output token JSON and streaming mode. This proves SDK/adapter serialization on the installed test dependency graph, not OpenAI live-service behavior.

### SDK retry construction and real application composition

`src/AI.OpenAI/OpenAIServiceCollectionExtensions.cs:53-85` creates fresh SDK options, copies configured endpoint/transport and related host settings, sets `RetryPolicy = new ClientRetryPolicy(0)`, and only then constructs `new ChatClient(...)`. This avoids mutating shared options after they become read-only. The same factory constructs the keyed clients; no alternate untracked provider client was found.

`src/Agents.WebAPI/Program.cs:28-67` registers CTO, SRE, SoftwareEngineer and QAEngineer through that provider factory and the usage-tracking wrapper. Lines 113-125 register usage and policy services. BND2B-022 resolves all four keyed clients in one actual application instance.

`tests/AgentEvaluationTests/Usage/ProcessingTierCompositionIntegrationTests.cs:283-298` (BND2B-023) supplies `retryPolicy: new ClientRetryPolicy(3)` through the existing test-host options replacement, calls the actual composed SRE client, asserts the provider exception, then asserts `Assert.Single(handler.Requests)`. This is the required evidence that the production provider factory overrides a retry-enabled incoming option. BND2B-020 and BND2B-021 similarly verify actual composed HTTP 500 nonstreaming and HTTP 503 streaming failures each yield a provider exception and one handler request.

The request count bounds only observed SDK sends to the configured synthetic handler for exercised cases. It does not bound redirects, transport-internal retries, proxy/network retransmission, provider-side processing after a lost response, agent/function loops, or billing events.

### Missing integrated failed-usage assertion (F002B-01)

In `ProcessingTierCompositionIntegrationTests.cs:236-268`, the 500/503 cases assert an exception and `Assert.Single(handler.Requests)`. They do not retrieve `IUsageRecorder` or assert a failed record. The usage wrapper’s failure recording behavior is supported by its `finally` path and separate generic failed-invocation tests, but no assertion in these actual-composition HTTP failure tests proves that the failure was recorded. This request is therefore **Partial**, not Passed. Exact deficiency is recorded in `identified-deficiencies.md`.

## Build, tests, regression preservation and packages

- Full solution build: `dotnet build src\AIOrganizationPlatform.slnx --no-restore --nologo --verbosity minimal` — **succeeded, 0 warnings, 0 errors**. Log: `build.log`.
- Test runner: Microsoft.Testing.Platform. Test discovery inventory: 346 entries (`discovered-tests.txt`). Full deterministic run: **354 passed, 0 failed, 0 skipped**. Runner-reported duration: **1.878 seconds** (`test-run.log`); TRX summed test-case duration recorded in `regression-reconciliation.txt` is 0.8454659 seconds. These are different timing measures, not conflicting execution counts.
- FIN-BOUND-001 baseline: 310 named executions. Current run: 354 named executions. **310 preserved, 0 missing, 44 new BND2B executions, all passed.** Reconciliation: `regression-reconciliation.txt`; exact inventories: `baseline-named-tests.txt`, `executed-tests.txt`, `new-test-executions.txt`, `missing-baseline-tests.txt`.
- Discovery is eight lower than execution because MTP lists one nine-row `[MemberData]` theory as one method; execution expands it into nine cases. Source: `tests/AgentEvaluationTests/Delegation/DelegationValidationTests.cs:9-109,111-117`. Baseline has the same behavior.
- TRX, JUnit and CTRF results: `test-results/fin-bound-002b.trx`, `test-results/fin-bound-002b.junit.xml`, `test-results/fin-bound-002b.ctrf.json`.
- Installed SDK: 11.0.101; repository `global.json` requests 11.0.100 with latest-patch roll-forward; target framework net10.0. Production WebAPI graph resolves OpenAI 2.14.0, Microsoft.Extensions.AI.OpenAI 10.11.0, Microsoft.Extensions.AI.Abstractions 11.0.1 and System.ClientModel 1.15.0. The AgentEvaluationTests graph resolves the same OpenAI and M.E.AI packages, but System.ClientModel 1.16.0. This test/production graph difference is an evidence caveat. Full package/reference inventories are `packages-*.txt`, `references-*.txt`, and `dependency-graph.txt`.

## Architecture, security and financial limitations

Project-reference review found the Application project provider-independent and referencing Contracts; OpenAI SDK packages are owned by `AI.OpenAI`; WebAPI composes the adapter; no circular project references were found. No new provider bypass, dependency, persistence change or middleware layer was introduced by FIN-BOUND-002B.

Existing bypasses remain outside this scope and are not represented as fixed: native service discovery, raw SDK/raw-request routes, replaceable transports/options, request mutation after wrapper-level validation, and unsupported billing/tool/modality pathways. See `docs/evaluations/fin-bound-002a/request-bypass-assessment.md` and the main `evaluation-report.md` for qualifications.

This evaluation does not set `BillingCoverageVerified=true`, create an unverified input-token bound, activate a production `RequestCostBoundPolicy`, authorize spending, establish atomic budget enforcement, add automatic refunds, or impose execution-wide request limits. SDK handler sends are not treated as verified provider attempts or billed-request counts. Live provider enforcement and billing remain unverified.

## Final determination and handoff

- **Does the approved FIN-BOUND-002B output-cap and SDK retry scope pass deterministic evaluation?** Yes, with the integrated usage-record evidence caveat below.
- **Did all acceptance criteria pass?** No. Actual-composition failed-usage recording is not directly asserted (F002B-01); closure should remain partial until the developer determines whether to add/accept this evidence.
- **Did the complete deterministic regression suite pass?** Yes: 354/354, with all 310 baseline names preserved and 44 new BND2B executions.
- **Are actual application output caps verified through synthetic serialization?** Yes, for requests reaching the configured synthetic handler, including omitted 2048, lower 512, structured output, loops/workflows, all four roles, and zero-send rejection. This is not live provider enforcement.
- **Is actual application SDK retry configuration verified?** Yes: actual composition overrides synthetic incoming `ClientRetryPolicy(3)` and exhibits one handler send; HTTP 500/503 failures surface as provider exceptions. This is not a transport-wide or billing bound.
- **Were new bypasses or architectural deficiencies introduced?** None identified in the evaluated changes; existing bypasses remain unresolved.
- **External provider request attempts / API expenditure?** 0 / $0.00.
- **Ready to close FIN-BOUND-002B?** **Not unconditionally; independent determination is Partial. Return control to the developer.**

Supporting machine-readable results: `evaluation-results.json`. Primary analysis and pre-existing worktree inventory: `evaluation-report.md`. Deficiency register: `identified-deficiencies.md`.
