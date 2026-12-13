# FIN-BOUND-002B-R1 — Closure evaluation brief

**Date:** 2026-12-10. **Branch:** `feature/fin-bound-002`. **Commit:** `f0250491a3afee7ef4457aa3073949bd88319872`. The worktree was dirty before this read-only evaluation; its initial inventory is `worktree-status.txt`. No source, tests, packages or configuration were edited, and no commit or push was made.

## Decision

**FIN-BOUND-002B is not ready for unconditional closure.** The original missing actual-composition failed-usage assertions have been added and pass, but the stricter R1 timestamp-validity assertion is incomplete. F002B-02 remains open: two policy source declarations and an OpenAI namespace in the Application copy remain. F002B-05 is traced to its exact test dependency, but production 1.15.0 vs test 1.16.0 runtime behavior equivalence is unverified. Full deterministic regression passed.

FIN-BOUND-002C can begin independent planning or implementation, but it must not rely on unverified production/test SDK parity or treat open findings as resolved. Owner acceptance or appropriate verification is required before an unconditional production-runtime retry claim.

## F002B-01 — original finding closed; timestamp criterion partial

`tests/AgentEvaluationTests/Usage/ProcessingTierCompositionIntegrationTests.cs:22-50,236-287` uses an actual isolated `WebApplicationFactory<Program>`, synthetic handler, and application-resolved keyed SRE client. Both BND2B-020 (HTTP 500 nonstreaming) and BND2B-021 (HTTP 503 streaming) assert a `ClientResultException`, one HTTP handler send, and obtain the recorder from `factory.Services.GetRequiredService<IUsageRecorder>()`. `src/Agents.WebAPI/Program.cs:47-65,81-83` injects this composed recorder into the tracking wrapper. No independent recorder/wrapper is substituted.

The shared helper at `ProcessingTierCompositionIntegrationTests.cs:380-428` asserts exactly one record, nonempty request GUID, SRE, OpenAI, requested `gpt-6-luna`, Standard tier, failed status, the correct streaming flag, `ClientResultException`, null input/output/total/cached token counts, false `HasUsageData`, false `HasCompleteTokenCounts`, ordered timestamps and nonnegative duration. Isolation plus exactly one call/send/record provides scenario correlation, not an explicit record-ID-to-HTTP-header correlation. Both cases passed. The original F002B-01 absence is **closed**.

The helper only asserts `CompletedAt >= StartedAt`: two default timestamps would pass. It does not assert non-default timestamps or bound them to the call. The wrapper obtains UTC timestamps (`src/Agents.Runtime/Middleware/UsageTrackingChatClient.cs:33-35,100-102,278-293`), but source behavior is not the explicit R1 assertion requested. **R1 timestamp requirement: Partial** (R1-01).

## F002B-02 — failed/open

There are two `OutputTokenLimitPolicy` source declarations, not one:

1. `src/Organization.Application/Services/Financial/OutputTokenLimitPolicy.cs:1-43`, still declared `namespace AI.OpenAI.Middleware;`.
2. `src/AI.OpenAI/Middleware/OutputTokenLimitPolicy.cs:1-43`, an identical old copy. The adapter excludes it using `<Compile Remove="Middleware\OutputTokenLimitPolicy.cs" />` at `src/AI.OpenAI/AI.OpenAI.csproj:9-10`; exclusion is not removal.

`AI.OpenAI.csproj:21-23` correctly references Application and Contracts; `src/Organization.Application/Organization.Application.csproj:13-34` does not reference OpenAI SDK packages. The project graph is acyclic (`project-references.txt`). The policy's behavior and 2048 host registration (`src/Agents.WebAPI/Program.cs:125`) remain intact, and policy/composition tests pass. Those facts do not close the explicit namespace and single-source requirements. **F002B-02 is open.**

## F002B-05 — exact dependency path and evidence limitation

`nuget-why-success.txt` shows:

- Production WebAPI -> AI.OpenAI -> OpenAI 2.14.0 -> System.ClientModel **1.15.0** (minimum 1.15.0). AI.OpenAI independently resolves the same version.
- `tests/AgentEvaluationTests/AgentEvaluationTests.csproj:13` directly references Microsoft.Agents.AI.OpenAI **1.28.0**, which requires System.ClientModel **>= 1.16.0**; the test graph resolves **1.16.0**.
- Assets, `.deps.json`, copied DLL product versions, and test host tracing (`assets-api-comparison.txt`; `host-trace.log:4122,4341,5924-5926`) support those versions. Trace confirms test host resolution, not production deployment behavior.

For the installed SDK XML docs, 65 relevant retry/pipeline/transport member names and their documentation bodies match. This does not establish implementation or retry-behavior equivalence. No isolated synthetic test under the standalone production dependency graph was performed. **Parity is unverified.** Dependency alignment is not demonstrated to be the only remedy; see `dependency-version-assessment.md` for evidence and disposition.

## Build and regression

- Full solution build: success, **0 warnings and 0 errors** (`build.log`), matching the prior zero-warning baseline.
- Microsoft.Testing.Platform: **354 passed, 0 failed, 0 skipped**, duration 1.864 seconds (`test-run.log` and `test-results/fin-bound-002b-r1.trx`).
- Compared current TRX names to both prior `docs/evaluations/fin-bound-002b/executed-tests.txt` and prior TRX: **354 preserved, zero missing, zero new**, with baseline inventory and TRX agreeing (`regression-reconciliation.txt`). The current named outcomes are in `executed-tests.txt`.
- Discovery lists 346 because one nine-row MemberData theory is listed once but executes nine times, a net difference of eight. A separate host-traced run also passed 354/354.

## Boundaries and handoff

No live provider call was intentionally made; observed external provider requests: **0**, API expenditure: **$0.00**. Tests use synthetic transports/guards; no independent host-wide network audit was collected. Live provider enforcement remains unverified. F002B-03/F002B-04 and existing bypasses remain outside scope: no claim is made of complete mediation, transport-wide attempts, execution-wide request limits, verified billable input bounds, complete billing coverage, or atomic budget enforcement.

**Return control to the developer.** See `evaluation-report.md`, `identified-deficiencies.md`, `dependency-version-assessment.md`, and `evaluation-results.json` for the detailed findings and supporting evidence.
