# FIN-BUDGET-001A-R1 compilation and regression evidence

## Repository snapshot

- Branch: `feature/FIN-BUDGET-001` (tracking `origin/feature/FIN-BUDGET-001`).
- Current HEAD: `5fcc120723c699b153c604bd931262fecd697ca0`; no R1 commit or push.
- `main`: `a5e44fdbebe5ce6e0e4042941512002079c91332`.
- Remote feature branch resolves to the same reviewed design commit.
- Working-tree changes are the eleven existing design Markdown files updated for R1 plus the seven R1 Markdown artifacts. No source, tests, application configuration, dependency manifest/version, test inclusion rule, or historical predecessor acceptance document changed.
- The initial design’s branch/commit statements remain historical snapshot statements. The branch and design commit were verified later by the independent reviewer and again in this remediation; no branch operation was performed during R1.

## SDK and framework

- `dotnet --version`: `11.0.101`.
- Repository SDK policy from `global.json`: 11.0.100 with latest-patch roll-forward.
- Existing contracts/test target: `net10.0`.
- Existing test project is `tests/AgentEvaluationTests/AgentEvaluationTests.csproj`; it explicitly excludes `Budget/**` at lines 12–14. R1 added no tests and did not alter discovery configuration.

## Isolated proposed-contract compile and checks

Temporary harness outside the repository: `C:\Users\josep\AppData\Local\Temp\budget-contract-r1\`. It referenced the actual `Organization.Contracts.csproj` and compiled all nine corrected R1 C# contract blocks: BudgetPeriod; approval provenance and immutable multi-period policy collection; one-to-one identity mapping; reservation provenance/snapshot; dispatch and authorization-consumption results; settlement/conflict/incident evidence; accounting components; monetary-bound coverage wrapper; and proposed ports. Test-only stubs supplied the new budget-domain result/handle types not yet implemented.

Successful command:

```text
dotnet run --project C:\Users\josep\AppData\Local\Temp\budget-contract-r1\BudgetContractHarness.csproj --property:OutputType=Exe --verbosity minimal
```

Result: exit code 0; `Organization.Contracts` and `BudgetContractHarness` compiled; executable deterministic checks passed for invalid `default(BudgetPeriod)`, the 9999-12 null exclusive end, exact `[start,end)` month membership, and duplicate dispatch returning `MayTransmit == false`. This is syntax and selected value-contract evidence only. Stubs and these checks do not verify store behavior, authorization races, provider gate integration, settlement, or concurrency safety.

## Deterministic regression suite

Command:

```text
dotnet test tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-restore --verbosity minimal
```

Result: **1,146 passed, 0 failed, 0 skipped**. This matches the independently supplied pre-R1 deterministic baseline of 1,146 executions. This run was not separately network-isolated by the remediation; the independent reviewer reported network-isolated discovery/execution for CI run #56 (`49218995966`, job `151416001569`) before R1. No live provider request was intentionally run; provider expenditure remains `$0.00`.

## Rebuild

Command:

```text
dotnet build tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-restore --verbosity minimal -t:Rebuild
```

Result: exit code 0, **34 warnings, 0 errors**. Existing diagnostics are xUnit analyzer `xUnit1051` warnings in unchanged test files; the R1 work changed no test/source code. This matches the provided pre-R1 warning count; no build errors were introduced.

## Scope and evidence limitations

No test was added for budget behavior because this assignment prohibits test modifications and implementation. The suite passing is regression evidence for unchanged existing behavior, not acceptance of budget enforcement. Future budget test names and inclusion assertions are specified in main document 10 and contract document 05. CI run #56 and its network-isolation property are cited as historical independent-review evidence and were not re-run in this remediation. No production inference activation, deployment, issue update, commit, push or branch change occurred.