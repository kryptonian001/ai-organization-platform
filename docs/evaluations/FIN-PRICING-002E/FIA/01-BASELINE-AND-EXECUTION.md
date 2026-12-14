# FIN-PRICING-002E FIA — Baseline and execution evidence

## Scope and starting state

This supplement records the financial-integrity verification and authorized, minimal remediations performed on the existing feature branch. It does not replace or rewrite the eight historical FIN-PRICING-002E implementation evaluations.

| Item | Observed |
|---|---|
| Branch | `feature/FIN-PRICING-002E` |
| Starting/ending implementation base | `bf08f81c77cbb1d1d90d52c4f45604a9c360fdc3` |
| SDK | .NET SDK `11.0.101` |
| Test target | `net10.0` |
| Starting worktree | Clean |
| Branch advancement during FIA | None |
| Dependency manifests | Unchanged |

The accepted implementation commit was present, as were the FIN-PRICING-002D handoff and all eight original FIN-PRICING-002E evaluation documents. The task was executed without commit, push, merge, issue closure, deployment, or live provider request.

## Executed deterministic baseline and final regression

| Metric | FIA starting tree | FIA final tree |
|---|---:|---:|
| Discovered entries | 1,131 | 1,138 |
| CTRF executions | 1,139 | 1,146 |
| Passed | 1,139 | 1,146 |
| Failed | 0 | 0 |
| Skipped | 0 | 0 |

All 1,139 starting passing identities occur as passing identities in the final CTRF report. The comparison used exact CTRF test names and status counts; no parameter-name normalization was needed with the repository's xUnit CTRF procedure. The seven added executions are the new deterministic FIA regression cases. Discovery and execution totals differ because theory rows are expanded at execution.

Commands executed on the final source:

```text
dotnet build src\AIOrganizationPlatform.slnx --no-restore -t:Rebuild
dotnet test tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-build --no-restore --no-ansi --no-progress --seed 12345 --report-xunit-ctrf --report-xunit-ctrf-filename final-mtp.ctrf.json --results-directory <session-evidence-directory>
dotnet test tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-build --no-restore --list-tests json
```

The focused `EstimatedUsageCostCalculatorTests` run passed **18/18**, with no failures or skips. Final full-suite CTRF and TRX both report **1,146 passed, 0 failed, 0 skipped**. The clean solution rebuild reports **0 errors and 34 warnings**, matching the accepted predecessor's known analyzer-warning count. No warning was introduced in the changed estimator or test code.

## Retained machine-readable evidence

Session evidence (outside the repository):

```text
C:\Users\josep\AppData\Local\Microsoft\VisualStudio\CopilotCli\session-state\files\FIN-PRICING-002E-FIA-baseline\discovery.json
C:\Users\josep\AppData\Local\Microsoft\VisualStudio\CopilotCli\session-state\files\FIN-PRICING-002E-FIA-baseline\results.json
C:\Users\josep\AppData\Local\Microsoft\VisualStudio\CopilotCli\session-state\files\FIN-PRICING-002E-FIA-baseline\results.trx
C:\Users\josep\AppData\Local\Microsoft\VisualStudio\CopilotCli\session-state\files\FIN-PRICING-002E-FIA-baseline\targeted-red.txt
C:\Users\josep\AppData\Local\Microsoft\VisualStudio\CopilotCli\session-state\files\FIN-PRICING-002E-FIA-final\dotnet-test-discovery.json
C:\Users\josep\AppData\Local\Microsoft\VisualStudio\CopilotCli\session-state\files\FIN-PRICING-002E-FIA-final\final-mtp.ctrf.json
C:\Users\josep\AppData\Local\Microsoft\VisualStudio\CopilotCli\session-state\files\FIN-PRICING-002E-FIA-final\final.trx
C:\Users\josep\AppData\Local\Microsoft\VisualStudio\CopilotCli\session-state\files\FIN-PRICING-002E-FIA-final\full-rebuild.log
```

The documented xUnit MTP CTRF command was used for the final exact-identity comparison. TRX was captured by the xUnit in-process runner. An earlier exploratory invocation used unsupported generic reporter option names; it ran zero tests and is not included as evidence. No project dependency was added to obtain reports.

## CI and expenditure limits

The accepted CI run #50 applies to starting commit `bf08f81c77cbb1d1d90d52c4f45604a9c360fdc3`, not the modified working tree. Network-isolated CI for this FIA source was **not run** because the owner prohibited commit/push and the hosted workflow requires a pushed revision. It remains an acceptance blocker and is not claimed as passed. No provider API request was made; authorized provider expenditure remains **$0.00**.
