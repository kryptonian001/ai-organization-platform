# FIN-PRICING-002E — Deterministic test and regression results

## Starting and final results

| Metric | Starting commit `57c8c97d801655f52a7e038c3ff1d4c20f5ac5a9` | Final working tree |
|---|---:|---:|
| Discovered entries | 1,119 | 1,131 |
| CTRF executions | 1,127 | 1,139 |
| Passed | 1,127 | 1,139 |
| Failed | 0 | 0 |
| Skipped | 0 | 0 |

The starting and final discovery JSON and CTRF reports were retained under session evidence files `FIN-PRICING-002E-baseline` and `FIN-PRICING-002E-final`. After the final optional-evidence adjustment, the full deterministic suite was rerun and its CTRF report retained under `FIN-PRICING-002E-final-rerun`; it produced the same final counts. CTRF parameterized executions are not the same count as discovery entries.

## Commands and comparator

Baseline and final tests used the repository procedure and fixed seed:

```text
dotnet test tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-ansi --no-progress --seed 12345 --report-xunit-ctrf --report-xunit-ctrf-filename results.json --results-directory <session-evidence-directory>
```

Discovery used:

```text
dotnet test tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-build --list-tests json --no-ansi --no-progress
```

The required `.github/scripts/compare_test_results.py` was run on the retained reports:

```text
Baseline: 1127 tests, 1127 passed
Current: 1139 tests, 1139 passed
No previously passing tests regressed or disappeared.
```

The comparison was rerun against the post-adjustment CTRF report with the same result: 1,127 baseline passes retained among 1,139 current passes, with no previously passing tests regressed or disappeared. The repository script unit suite (`python -m unittest discover -s .github\scripts -p "test_*.py" -v`) passed **12/12** tests.

## Build

A complete solution rebuild was run with `dotnet build src\AIOrganizationPlatform.slnx --no-restore -t:Rebuild` and the Visual Studio build action. Result: **0 errors, 34 warnings**. This matches the predecessor's documented 34-warning baseline. No warnings were emitted from the new estimator, estimate metadata, validator, application registration, or estimator test files. The warning set remains existing repository analyzer debt; no warning cleanup was folded into this feature.

## Isolation and expenditure

The tests ran on Windows and were not placed in the repository's Linux network namespace. The established network-isolated CI workflow was not run: triggering it would require separately authorized commit/push, which was not given. Therefore network-isolated verification is **BLOCKED / not claimed** and remains an independent acceptance blocker. The composition test's external-provider guard observed zero requests; all new estimator fixtures are local synthetic records and catalogs. No external provider inference/API was invoked; authorized provider API expenditure was **$0.00**. No independent provider billing telemetry was available.
