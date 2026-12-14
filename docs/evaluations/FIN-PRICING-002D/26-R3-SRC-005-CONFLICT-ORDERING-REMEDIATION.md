# R3-SRC-005 — Conflict Ordering Remediation

## Disposition

Implemented the narrowly scoped conflict-detection correction. Both candidate orderings now produce the same invalid accounting disposition for conflicting calculated and estimated financial records, including when the employee-matching record is not first. This report does not claim independent acceptance of FIN-PRICING-002D.

## Starting state

- Branch: `feature/FIN-PRICING-002D`
- Verified starting commit: `e42c029348c80a310def1261bca3ce8f170b96c2`
- Initial worktree: clean before the SRC-005 regression tests were added.
- Pre-change deterministic reference: 1,104 passing executions in the retained FIN-PRICING-002D R3 result report.
- API expenditure authorized: `$0.00`.

## Root cause and production change

In the financial-only `usage is null` aggregation path, the implementation selected the first candidate matching the attribution query, but then compared that selection only to `candidates.Skip(1)`. When the matching candidate was second, this skipped the first (nonmatching) candidate—the conflicting record that needed to invalidate the request. The request was consequently counted as valid and its monetary value could enter the corresponding subtotal.

The sole production change in `src/Organization.Application/Services/Financial/UsageCostAggregator.cs` replaces:

```csharp
candidates.Skip(1).Any(record => !selected.IsFinanciallyEquivalentTo(record))
```

with:

```csharp
candidates.Any(record => !selected.IsFinanciallyEquivalentTo(record))
```

The existing selected-record null handling, conditional invalid result, diagnostic reason, and normalization are unchanged. The separate usage-evidence comparison where the first candidate is explicitly the reference record was not modified. No other production behavior, dependency, interface, configuration, or architecture was changed.

## Regression tests and red-green evidence

Added two parameterized tests in `FinancialCalculationProvenanceTests.cs`; each runs with `matchingCandidateFirst` both true and false:

- `R3_SRC_005_ConflictingCalculatedCandidatesAreInvalidInEitherOrder`
- `R3_SRC_005_ConflictingEstimatedCandidatesAreInvalidInEitherOrder`

Both use `FinancialCostTestData` and the deterministic calculator. They verify the single unique request is invalid, the selected employee attribution remains `CTO`, the relevant calculated/estimated request count is zero, every monetary amount and applicable subtotal is null, and complete financial exposure is false. The existing `R3_027_AttributionFilterCannotConcealSelectedRequestsConflictingSubmission` test and execution identity remain present and passing.

**Before the production correction**, focused execution with seed `12345` produced 4 executions: 2 passed and 2 failed. The matching-first cases passed. The nonmatching-first cases failed at their invalid-request-count assertions, each reporting `Expected: 1` and `Actual: 0`:

- `R3_SRC_005_ConflictingCalculatedCandidatesAreInvalidInEitherOrder(matchingCandidateFirst: False)`, test source line 461.
- `R3_SRC_005_ConflictingEstimatedCandidatesAreInvalidInEitherOrder(matchingCandidateFirst: False)`, test source line 503.

**After the correction**, the same focused run passed: 4 passed, 0 failed, 0 skipped. Thus both orderings passed for both financial statuses.

## Deterministic regression results

| Measurement | Pre-change reference | Post-change |
|---|---:|---:|
| Discovered test nodes | 1,096 | 1,100 |
| Executed test cases | 1,104 | 1,108 |
| Passed | 1,104 | 1,108 |
| Failed | 0 | 0 |
| Skipped | 0 | 0 |

The post-change run used the repository's deterministic seed (`--seed 12345`). The current CTRF report and test-discovery JSON are retained outside the repository in session-local evidence; they are not checked-in artifacts. The serial full solution rebuild succeeded with **0 errors and 34 warnings** (68 emitted warning lines); these were existing xUnit analyzer diagnostics, with none emitted for the changed production or test files. `git diff --check` passed.

The repository comparator `.github/scripts/compare_test_results.py` was run on the retained 1,104-execution R3 reference and current CTRF result using the available session-local Python interpreter. Result: **“No previously passing tests regressed or disappeared.”** It counted 1,104 baseline passing executions and 1,108 current passing executions. The four added parameterized executions are the SRC-005 cases listed above.

The complete existing suite passed, including existing coverage for identical duplicate deduplication, conflicting duplicate invalidation, standalone estimates, unresolved financial-only actual amounts, preservation of original evidence, calculation provenance, and R2 negative-retention validation. The only modified production file contains the single authorized one-line behavioral change; the other modified source file is the requested regression-test file.

## Network isolation, provider requests, and expenditure

Local test and build execution took place on Windows and was not network-isolated. The repository's established isolation process requires a usable Linux network-namespace environment, which was not available for this run. No external provider request was intentionally made, and no provider API expenditure was incurred: **`$0.00`**. Because process-level network isolation and external-request telemetry were not available, this report does not claim independent proof of zero network traffic or mark the isolated CI criterion as verified. No commit, push, merge, or deployment was performed.

## Remaining limitations and deviations

- Network-isolated CI verification remains unavailable in this Windows environment; obtain that evidence through the authorized isolated CI procedure.
- The first full-suite command included unsupported VSTest `--logger` syntax for Microsoft Testing Platform and ran zero tests. It was corrected to the supported CTRF options and rerun successfully; all reported full-suite results are from the successful run.
- Independent acceptance remains pending. The separate duplicate-usage filtering deficiency and all other previously documented FIN-PRICING-002D limitations remain outside this remediation.
