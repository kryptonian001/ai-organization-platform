# FIN-BUDGET-001A — Repository baseline

## Scope and reproducibility

Read-only baseline for FIN-BUDGET-001A. Repository: `kryptonian001/ai-organization-platform`. Captured 2026-12-13 (local environment time), before documentation creation.

| Item | Observed value |
|---|---|
| Current branch | `main` |
| Current commit / `main` commit | `a5e44fdbebe5ce6e0e4042941512002079c91332` |
| Worktree before this task | clean (`git status --short --branch`: `## main...origin/main`) |
| Proposed `feature/FIN-BUDGET-001` | absent from local branches and GitHub branch listing; only protected `main` returned |
| Current task issue | #119 open; parent #20 open |
| GitHub #120–#124 | open, Todo; the scopes match B–F in the assignment |
| Solution file | no `.sln` discovered; Visual Studio reports the seven projects listed below |
| Accepted implementation | `37b753488a31a05f2fd48eb8f118910ed65e5383` is an ancestor of current HEAD |
| Final FIA acceptance docs | `ef6f174ce8dc5d06c5c4e6f18717e38f00918e7e` is an ancestor of current HEAD |

**Branch restriction:** because the proposed feature branch does not exist, no branch was created or switched. Work remains on `main`; only this authorized design-document footprint is intended to change. No commit, push or issue-state update was performed.

## SDK, target frameworks and package baseline

`global.json` requests SDK `11.0.100` with `latestPatch`; installed SDK is `11.0.101`. `dotnet test` ran under SDK 11.0.101. Projects target `net10.0`; SDK/runtime evidence is available from `dotnet --info` (installed .NET 10 runtime 10.0.16 and .NET 11 runtime 11.0.1).

Selected installed package versions from project manifests: OpenAI 2.14.0; Microsoft.Extensions.AI.OpenAI 10.11.0; Microsoft.Extensions.AI.Abstractions 11.0.1; Microsoft.Agents.AI and Workflows 1.28.0; Microsoft.NET.Test.Sdk 18.12.0; xunit.v3 4.0.4; xunit.runner.visualstudio 4.0.2; OpenTelemetry.Api 1.21.0. No dependency or package API is proposed for this design.

Projects: `Organization.Contracts`, `Organization.Application`, `Organization.Infrastructure`, `Agents.Runtime`, `AI.OpenAI`, `Agents.WebAPI`, and `tests/AgentEvaluationTests`. Project references establish Contracts as a dependency of Application; Infrastructure depends on Application and Contracts; Runtime depends on Application and Contracts; AI.OpenAI depends on Application and Contracts; WebAPI composes all layers. Exact relevant references are in the project files cited by document 09. Test project explicitly excludes `Budget/**` from compile/resources/content (`AgentEvaluationTests.csproj:11-15`); future tests must account for this existing exclusion rather than assume that a new directory is discovered.

## Executed deterministic baseline

Commands executed without live provider requests:

```text
dotnet test tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-restore --verbosity minimal
dotnet build tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-restore --verbosity minimal
dotnet build tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-restore --verbosity minimal --target:Rebuild
```

Observed test result: **1,146 passed, 0 failed, 0 skipped**, duration approximately 3.3 seconds. Incremental build: 0 warnings, 0 errors. Full `Rebuild`: **34 warnings, 0 errors**. Existing warnings are xUnit analyzer diagnostics (including xUnit1051 cancellation-token usage and xUnit2031 assertion filtering), reported in existing test files; the full-rebuild output is the authority for the warning count. The 34-warning count agrees with the accepted historical baseline but this execution does not establish exact warning-location equivalence.

Test inventory is the one existing test project; the executed count is 1,146 test cases, not a count of test methods or distinct identities. Existing focused files include `FinancialCompositionTests`, `RequestCostBoundCalculatorTests`, `ActualUsageCostCalculatorTests`, `UsageTrackingTests`, and `StreamingUsageTrackingTests`. There is no budget implementation/test suite in the accepted architecture; the test project’s `Budget/**` exclusion must be resolved only in a later authorized task if the chosen test location requires it.

## Historical acceptance evidence inspected

- `docs/evaluations/FIN-PRICING-002D/28-FINAL-INDEPENDENT-ARCHITECTURAL-ACCEPTANCE.md` (commit `ef6f...`): accepted with limitations; organization attribution and currency filtering deferments were owner-approved; production inference not authorized.
- `docs/evaluations/FIN-PRICING-002E/FIA/09-FINAL-INDEPENDENT-FINANCIAL-INTEGRITY-ACCEPTANCE.md`: accepted with documented limitations; FIA-CLOSE-001 is owner-approved; 1,146 historical passes, 34 warnings; no durability, invoice reconciliation, reservation enforcement, or provider billing certainty.
- `docs/evaluations/FIN-BOUND-002E-B/HANDOFF-FINANCIAL-RESERVATIONS.md`: monetary reservation at the existing request gate after accepted input assessment; estimates never verified; unknown usage remains unknown; do not activate AllowEstimates absent mandatory reservations and do not weaken startup block.
- FIN-BOUND-001 evidence is documented by `docs/evaluations/fin-bound-002a/identified-deficiencies.md` and `recommended-implementation.md`, not a directory literally named FIN-BOUND-001. These explicitly state that FIN-BOUND-001 supplied pure bound calculation only and no budget authority.
- FIN-BOUND-002 trusted policy/gate evidence: `docs/evaluations/fin-bound-002d/POLICY-ENFORCEMENT.md`, `COMPOSITION-VERIFICATION.md`, `CHATGPT-BRIEF.md`; input-bound and bypass limitations: `docs/evaluations/fin-bound-002a/input-token-bound-assessment.md`, `billing-coverage-assessment.md`, and 002A deficiencies.
- FIN-PRICING-002C metadata limitations: `docs/evaluations/FIN-PRICING-002C/08-METADATA-LIMITATIONS.md`.

See documents 02, 07 and 08 for findings and preserved limitations. Historical documents were not modified.