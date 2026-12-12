# FIN-BOUND-002B-R1 — Remediation closure evaluation

**Date:** 2026-12-10  
**Branch:** `feature/fin-bound-002`  
**Commit:** `f0250491a3afee7ef4457aa3073949bd88319872`  
**Decision:** **Not ready for unconditional closure.** The original missing failed-record assertions are now present, but F002B-02 remains open, R1's timestamp-validity assertion is incomplete, and production/test SDK retry behavior has not been shown equivalent. Return control to the developer.

## Scope and baseline

This evaluation used source inspection, installed dependency/SDK inspection, synthetic tests and deterministic local builds. It did not edit production source, tests, dependencies or application configuration, implement remediation, commit, push or intentionally invoke an external provider. Evaluation artifacts are limited to `docs/evaluations/fin-bound-002b-r1/`. The working tree was already dirty; the full start-state inventory is `worktree-status.txt`. Installed SDK and runtime details are in `environment.log`. No package restore or version change was performed.

| Item | Result | Evidence |
|---|---|---|
| Original F002B-01, failed usage records on composed provider errors | **Closed** | Tests BND2B-020/021 now assert one failed record from the composed recorder; both passed. |
| R1 timestamp-validity assertion | **Partial** | Tests assert ordered timestamps and nonnegative duration, not non-default or call-bounded timestamps. |
| F002B-02, policy ownership | **Failed / open** | Two source declarations remain; Application file retains `AI.OpenAI.Middleware` namespace; old adapter copy is excluded from compilation rather than removed. |
| F002B-05 | **Investigated; behavior unverified** | Standalone production graphs resolve 1.15.0; test runtime resolves 1.16.0 from direct `Microsoft.Agents.AI.OpenAI 1.28.0` test dependency. Relevant documented API names/descriptions match, but behavior equivalence is not proven. |
| Build and named regression | **Passed** | Build 0 warnings/errors; 354 passed, zero failed/skipped; all 354 prior named executions preserved, no additions or losses. |
| Live provider / billing | **Unverified by design** | No authorized external AI requests or spending. Observed external provider attempts: 0; expenditure: $0.00. Tests use synthetic handlers/guards. No independent host-wide network audit was collected. |

## F002B-01: actual composed failed usage

`tests/AgentEvaluationTests/Usage/ProcessingTierCompositionIntegrationTests.cs:22-50` creates an actual `WebApplicationFactory<Program>` using the existing synthetic host and injects a synthetic HTTP transport. BND2B-020/021 at lines 236-287 each create a fresh factory, resolve keyed SRE `IChatClient`, invoke it once, assert exact `ClientResultException`, assert one handler request, and resolve `IUsageRecorder` from the same application's service provider. `src/Agents.WebAPI/Program.cs:47-65,81-83` wires the same resolved singleton recorder into `UsageTrackingChatClient`. `src/Organization.Infrastructure/Usage/InMemoryUsageRecorder.cs:7-22` stores the instance's records in its own queue. No separate recorder or independently constructed middleware is used by these scenarios.

The shared test helper at `ProcessingTierCompositionIntegrationTests.cs:380-428` asserts exactly one record, nonempty request GUID, SRE, OpenAI, requested `gpt-6-luna`, Standard tier, failed status, expected streaming boolean, `ClientResultException`, null input/output/total/cached counts, `HasUsageData == false`, `HasCompleteTokenCounts == false`, `CompletedAt >= StartedAt`, and nonnegative duration. Because the factory and single call are isolated, one send and one record are correlated by scenario cardinality; no comparison ties the generated record ID to an HTTP request header.

The original F002B-01 absence is closed. However, the assertion permits default timestamps: `DateTimeOffset.MinValue >= DateTimeOffset.MinValue` is true. `src/Agents.Runtime/Middleware/UsageTrackingChatClient.cs:33-35,100-102,278-293` obtains timestamps from `DateTimeOffset.UtcNow`, providing source evidence, not the explicitly requested non-default/valid timestamp assertion. R1-01 remains partial.

## F002B-02: policy ownership

- Both `src/AI.OpenAI/Middleware/OutputTokenLimitPolicy.cs:1-43` and `src/Organization.Application/Services/Financial/OutputTokenLimitPolicy.cs:1-43` declare `AI.OpenAI.Middleware.OutputTokenLimitPolicy`. Their current SHA-256 hashes match. The adapter project excludes the old file via `<Compile Remove="Middleware\OutputTokenLimitPolicy.cs" />` at `src/AI.OpenAI/AI.OpenAI.csproj:9-10`. Therefore one declaration is compiled but **two declarations remain in source**; the old implementation has not been removed.
- The Application copy's namespace is still `AI.OpenAI.Middleware`, not an Application namespace. It is not provider SDK dependent in its implementation, but this fails the explicit ownership namespace requirement.
- `AI.OpenAI.csproj:21-23` references Application and Contracts in the intended direction; `src/Organization.Application/Organization.Application.csproj:13-34` has no OpenAI SDK package reference and references Contracts. `project-references.txt` shows an acyclic project graph.
- The two policy files are identical, with immutable maximum, unchanged default/validation behavior; `src/Agents.WebAPI/Program.cs:125` retains maximum 2048. BND2B-001–009, BND2B-015 and both architecture composition tests pass. A green build does not prove the explicit source-removal and namespace criteria.

F002B-02 remains **open**.

## F002B-05: dependency investigation

See `dependency-version-assessment.md`, `nuget-why-success.txt`, `assets-api-comparison.txt` and `host-trace.log`. Exact cause: `tests/AgentEvaluationTests/AgentEvaluationTests.csproj:13` directly references `Microsoft.Agents.AI.OpenAI 1.28.0`, which requires `System.ClientModel >= 1.16.0`. Standalone WebAPI and AI.OpenAI resolve 1.15.0 through OpenAI 2.14.0. Tests resolve and host-load 1.16.0. The installed relevant documented retry/transport/pipeline member identifiers and documentation match between versions, but that is not behavioral equivalence. Synthetic retry results under the test graph are not proof for standalone 1.15.0. No forced package alignment was made or is required as the only possible disposition.

This discrepancy blocks an unconditional standalone production-runtime retry verification claim until equivalent production-graph evidence exists or the owner explicitly accepts the limitation. FIN-BOUND-002C can begin independent planning and implementation, but dependent acceptance or claims must account for the unresolved graph and other blockers.

## Regression and build evidence

- `dotnet build src\AIOrganizationPlatform.slnx --no-restore --nologo --verbosity minimal` — succeeded, **0 warnings and 0 errors** (`build.log`), matching the prior zero-warning baseline.
- Configured Microsoft.Testing.Platform suite — **354 passed, 0 failed, 0 skipped**, runner duration **1.864 seconds** (`test-run.log`), with test reports in `test-results/`.
- `regression-reconciliation.txt` compares the current TRX test-name multiset with both prior `docs/evaluations/fin-bound-002b/test-results/fin-bound-002b.trx` and `docs/evaluations/fin-bound-002b/executed-tests.txt`: 354 baseline executions, 354 current, zero missing, zero added, zero differences between baseline TRX and prior named inventory. Current names/outcomes/durations: `executed-tests.txt`.
- `discovered-tests.txt` lists 346 methods/rows; the known nine-row MemberData theory is listed once by discovery and expands to nine executions, net +8. Full execution inventory and TRX, rather than total counts alone, provide preservation evidence.
- The separately traced deterministic execution also passed 354/354; its runner duration includes tracing overhead (`runtime-trace-test.log`).

## Security and financial scope

Synthetic provider handlers and the guard in `tests/AgentEvaluationTests/Infrastructure/SyntheticIntegrationTestHost.cs:58-107` prevent live sends on exercised synthetic integration paths. The evaluation made no intentional external provider request. **Observed provider requests: 0; API expenditure: $0.00.** No independent system-wide network capture was collected, so the count is based on the controlled test design and run, not a global network audit.

This work does not establish complete provider mediation, transport-wide attempt bounds, execution-wide request limits, verified billable input token bounds, complete billing coverage, atomic budget enforcement, live provider-side enforcement, or a billing count. F002B-03 and F002B-04 remain outside remediation scope. Existing native/raw SDK paths, transport replacement, request mutation and unsupported billing features remain unresolved.

## Final determination

F002B-01's original evidence gap is closed; the additional R1 timestamp assertion is partial. F002B-02 remains open. F002B-05 is traced to its exact test dependency but runtime behavior parity remains unverified. All named regressions pass. **FIN-BOUND-002B is not ready for unconditional closure.** FIN-BOUND-002C may start independent work but must not assume these gaps are resolved. No remediation or package change was performed. Return control to the developer.
