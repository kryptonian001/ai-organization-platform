# FIN-PRICING-002D - Deterministic Test Results

## Final local evaluation

| Metric | Baseline | Current |
|---|---:|---:|
| Discovered test cases | 958 | 1,026 |
| Executed test cases | 966 | 1,034 |
| Passed | 966 | 1,034 |
| Failed | 0 | 0 |
| Skipped | 0 | 0 |
| Full-solution build warnings | 34 | 34 |
| Full-solution build errors | 0 | 0 |

The repository comparator `.github/scripts/compare_test_results.py` was run on CTRF reports and returned: `No previously passing tests regressed or disappeared.` Current execution growth is 68 cases. Baseline/current discovery and execution counts are reported separately because the test runner's listed discovery nodes and CTRF execution instances are distinct formats.

## Commands

- Baseline and current test execution: `dotnet test tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-ansi --no-progress --seed 12345 --report-xunit-ctrf --report-xunit-ctrf-filename results.json --results-directory <temporary-evidence-directory>`.
- Discovery: `dotnet test tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-build --list-tests json --no-ansi --no-progress`.
- Build: `dotnet build src\AIOrganizationPlatform.slnx --no-restore -t:Rebuild`.
- Regression: `python .github/scripts/compare_test_results.py <baseline-CTRF> <current-CTRF>`.

The baseline was run from a temporary detached worktree at the requested base. Current and baseline executions used test hosts, synthetic transport or mocks. No live OpenAI requests were made; API expenditure for the evaluated runs was $0.00. The local Windows process was not run inside the Linux network-namespace isolation used by CI. Isolated CI is still required and is not claimed as passed.

## Added test evidence

- `ActualUsageCostCalculatorTests`: evidence status/source validation; missing and invalid categories; pricing context, history and boundaries; deterministic decimal formula, precision and overflow; explicit unknown/unsupported/unauthorized outcomes.
- `UsageCostAggregationTests`: duplicate identity, conflict, concurrency, unknown exposure retention, organizational filters, currency isolation, half-open time window, empty/zero/unknown/mixed aggregates, and estimate separation.
- `ActualFinancialApplicationTests`: actual composition, four registered roles, MAF provider-call count, endpoint bypass protection, and financial failure/exception precedence.
- `BillingMetadataConcurrencyTests` and `BillingMetadataApplicationAcceptanceTests`: assertions now also verify each financial result matches the corresponding recorded request during out-of-order completion, cancellation, interleaved streams, MAF tool-loop execution and unscoped follow-up.

See `08-COST-001-120-TRACEABILITY.md` and `09-FCA-001-042-TRACEABILITY.md` for requirement-by-requirement dispositions. Passing the suite is not asserted to prove every provider behavior or every criterion.
