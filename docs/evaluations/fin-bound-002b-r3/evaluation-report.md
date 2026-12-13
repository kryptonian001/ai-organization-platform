# FIN-BOUND-002B-R3 — Final closure evaluation

**Date:** 2026-12-10  
**Branch / HEAD:** `feature/fin-bound-002` / `f0250491a3afee7ef4457aa3073949bd88319872`  
**Final determination (updated by targeted closure verification):** **FIN-BOUND-002B is ready for formal closure within its approved deterministic scope.** The original R3 run found F002B-02 open; the subsequent targeted verification confirmed that the obsolete `<Compile Remove>` entry is now absent, the policy source is singular and owned by Organization.Application, and the complete 354-test regression suite passes. F002B-05, R1-01 and F002B-01 remain closed. This determination does not close live-provider, billing, transport or budget limitations.

## F002B-02

Exactly one source declaration exists:

- `src/Organization.Application/Services/Financial/OutputTokenLimitPolicy.cs:1-43`
- Namespace: `Organization.Application.Services.Financial`
- Maximum behavior and host 2048 registration remain intact.

The obsolete `src/AI.OpenAI/Middleware/OutputTokenLimitPolicy.cs` file is absent. A source/glob scan found no second policy declaration. `AI.OpenAI.csproj` references Application and Contracts. Application has no OpenAI or System.ClientModel package and project references are acyclic. The policy implementation is unchanged.

**Original R3 finding (preserved):** the prior R3 snapshot still contained `<Compile Remove="Middleware\OutputTokenLimitPolicy.cs" />` at line 10 and correctly left F002B-02 open at that time. The targeted follow-up below supersedes that status based on the current project file and verified regression; no source or configuration was changed by the evaluation.

## F002B-05

The direct `Microsoft.Agents.AI.OpenAI` package reference is absent from `tests/AgentEvaluationTests/AgentEvaluationTests.csproj`, and a workspace search found no package reference. Package removal and graph alignment are therefore verified.

`dotnet nuget why` and assets report:

- Agents.WebAPI: System.ClientModel 1.15.0.
- AI.OpenAI: System.ClientModel 1.15.0.
- AgentEvaluationTests: System.ClientModel 1.15.0.

The runtime/copied DLL product versions agree at 1.15.0+6366473d5584b140bda80ddd1120c2f67e5d2658. The test `deps.json` and runtime trace select test output `System.ClientModel.dll` with assembly 1.15.0.0. See `aligned-versions.txt`, `dependency-inventory.txt`, and `host-trace.log`. The trace can contain framework/shared probe entries for 1.16.0, but the test application asset and selected test output assembly are 1.15.0; this is distinct from package parity based only on declarations.

Existing synthetic tests pass under the aligned runtime:

- Direct 408, 429, 500, 502, 503 and 504 statuses: one handler send.
- Direct streaming 503: one handler send.
- Actual application 500 nonstreaming: one send, provider exception, failed usage record.
- Actual application 503 streaming: one send, provider exception, failed usage record.
- Host replacement with `ClientRetryPolicy(3)`: one send and approved factory zero-retry behavior remains effective.

No test functionality loss was found. F002B-05 is **closed** within deterministic synthetic scope. It does not establish complete transport or provider-attempt bounds.

## R1-01 and F002B-01

The shared helper in `tests/AgentEvaluationTests/Usage/ProcessingTierCompositionIntegrationTests.cs:380-436` asserts non-default `StartedAt` and `CompletedAt`, timestamp ordering, nonnegative duration, one record, request/model/tier/provider/role/status/error, null tokens and usage completeness. BND2B-020 and BND2B-021 use the actual application's recorder and pass. R1-01 and F002B-01 remain closed.

## Regression

- Build: **passed**, 0 warnings, 0 errors (`build.log`).
- Full suite: **354 passed, 0 failed, 0 skipped** (`test-run.log`, TRX/JUnit/CTRF in `test-results/`).
- R2 reconciliation: 354 R2/TRX executions and 354 R2 named inventory; 354 current; zero missing; zero added; zero differences (`regression-reconciliation.txt`).
- Discovery: 346 methods/rows because the known nine-row MemberData theory is represented once and executed nine times.

## Scope and final status

No live provider requests were made. Observed external provider request attempts: **0**. API expenditure: **$0.00**.

Existing limitations remain: no verified live OpenAI behavior, complete provider/transport mediation, transport-wide or execution-wide attempt bound, verified billable input bounds, complete billing coverage or atomic budget enforcement. F002B-03/F002B-04 remain out of scope.

**Updated closure status:** F002B-02 closed; F002B-05 closed; FIN-BOUND-002B formally closed within the approved deterministic scope. FIN-BOUND-002C may proceed while preserving all unrelated live-provider, billing, transport, input-bound and budget limitations.

## Targeted closure verification

Current `src/AI.OpenAI/AI.OpenAI.csproj` has no compile-removal entry for `Middleware\OutputTokenLimitPolicy.cs`; the obsolete adapter source is absent. A source scan finds exactly one policy declaration in Organization.Application's financial namespace; the host maximum remains 2048. The full solution build passed with zero warnings and errors (`build-closure-verification.log`). The full deterministic suite passed 354/354 (`test-closure-verification.log` and TRX/JUnit/CTRF under `test-results/closure-verification/`). Exact test-name comparison against prior R3 TRX/inventory found all 354 preserved, none missing and none added (`closure-verification-reconciliation.txt`; named results in `closure-verification-executed-tests.txt`). No live provider requests were made; API expenditure remains $0.00.

Exact source scan results (zero obsolete Compile Remove matches, no old source file, one declaration, one host 2048 registration) are in `closure-policy-verification.txt`. The current run duration was 1.824 seconds. The initial R3 finding and its original build/test evidence remain preserved above and in the original logs/reports. This addendum supersedes only the prior F002B-02 open status.
