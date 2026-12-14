# R3-SRC-006 — Duplicate Usage Filtering Remediation

## Scope and starting state

- Branch: `feature/FIN-PRICING-002D`; verified starting commit: `f901b35047f04b39f9c026083ccf07dd6fda5ac9`.
- The starting worktree was clean. The local pre-change deterministic execution passed 1,108 tests, with 0 failures and 0 skips.
- The production correction is limited to `UsageCostAggregator.cs` and `DevelopmentEndpointExtension.cs`. No recorder, interface, contract, pricing, dependency, runtime middleware, provider, or security-control changes were made.
- This report does not independently accept FIN-PRICING-002D or authorize advancement to FIN-PRICING-002E.

## Root causes and exact production diff

**SRC-006A:** Evidence-aware aggregation filtered individual usage records before grouping them by request ID. A duplicate with attribution outside the query disappeared before the existing duplicate-group rejection. Group first, select groups with at least one match, and choose a matching member for unresolved attribution:

```diff
 var selectedUsage = usage
-    .Where(record => Matches(query, record))
     .GroupBy(record => record.RequestId)
+    .Where(group => group.Any(record => Matches(query, record)))
     .OrderBy(group => group.Key)
     .ToArray();
@@
-    var expected = usageGroup.First();
+    var expected = usageGroup.First(record => Matches(query, record));
```

The existing `usageGroup.Count() != 1` rejection remains before financial processing and authoritative recalculation. The financial-only branch and SRC-005 correction are unchanged.

**SRC-006B:** The development cost endpoint passed `GetRecords(executionId)` to the aggregator, concealing records with the same request ID but a different execution ID. It now passes the recorder's available full usage snapshot and separately checks that the requested execution exists:

```diff
-var records =
-    recorder.GetRecords(executionId);
+var records = recorder.GetRecords();

-if (records.Count == 0)
+if (!records.Any(record => record.ExecutionId == executionId))
 {
     return Results.NotFound();
 }
```

The execution-filtered `UsageCostAggregationQuery`, financial snapshot and conflict identities remain unchanged. Other raw usage endpoints are untouched.

## Application consumer inventory

A search of the production `src` tree for `IUsageCostAggregator`, `UsageCostAggregator`, and aggregation invocations found one production evidence-aware consumer: `/test/usage/{executionId:guid}/cost` in `src/Agents.WebAPI/Extensions/DevelopmentEndpointExtension.cs`. It uses the four-argument overload with usage, financial records and recorded financial conflict IDs. `src/Agents.WebAPI/Program.cs` registers the service but is not an aggregation consumer. No additional production consumer requiring correction was identified. The contract still permits other callers to pass a prefiltered or incomplete population; its caller must supply the relevant complete population for cross-attribution duplicate detection.

## Regression cases

`FinancialCalculationProvenanceTests` adds:

- `R3_SRC_006_AttributionFiltersCannotConcealDuplicateUsage`: employee, execution, assignment and time filters, each in both input orders (8 executions). The matching usage has a genuine calculator-produced actual result. The test verifies matching attribution, invalid status and counts, null monetary categories/subtotals, incomplete exposure, no calculator invocation and unchanged input evidence.
- `R3_SRC_006_DuplicateUsageCannotContributeAnyMonetaryStatus`: calculated, genuine known-zero and estimated candidate amounts in both input orders (6 executions); duplicate usage remains invalid and cannot contribute any subtotal or invoke the calculator.
- `R3_SRC_006_IdenticalDuplicateUsageIsInvalidWithoutRecalculation`: preserves the existing policy of rejecting even identical duplicate usage.
- `R3_SRC_006_UnrelatedDuplicateGroupsAreExcludedAndUniqueUsageIsVerified`: an unrelated duplicate group is excluded, while selected unique usage remains a verified actual subtotal and is recalculated once.

`FinancialEndpointTests` adds:

- `R3_SRC_006_CrossExecutionDuplicateUsageIsInvalid`: actual HTTP request with an authentic calculator-produced result and duplicate request ID across executions A and B, in both recording orders (2 executions). It verifies HTTP 200, requested-execution attribution, invalid disposition and null amounts/subtotals.
- `R3_SRC_006_UnknownExecutionReturns404WithUnrelatedUsage`: verifies 404 despite other recorded usage.

Existing test methods and their execution identities were preserved. Existing `AssertUnverified` and `CountingCalculator` helpers, deterministic fixtures, actual web application factory and recorders are reused.

## Red-green execution evidence

All focused stages used `dotnet test tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-ansi --no-progress --seed 12345 --filter "FullyQualifiedName~R3_SRC_006" --output normal`. Full logs are retained in the session-local `FIN-PRICING-002D-R3-SRC-006` evidence directory.

| Stage | Passed | Failed | Skipped | Observation |
|---|---:|---:|---:|---|
| Tests added, before either production change | 3 | 16 | 0 | All 8 attribution/order cases, all 6 monetary-status/order cases and both endpoint/order cases failed. Each failed at the invalid-request-count assertion: expected 1, actual 0. The identical-duplicate, unrelated-group and unknown-execution controls passed. |
| Aggregator change only | 17 | 2 | 0 | All aggregation cases and the 404 control passed. Both actual HTTP cross-execution orderings still failed at the invalid-request-count assertion: expected 1, actual 0, demonstrating the endpoint's independent prefilter. |
| Aggregator and endpoint changes | 19 | 0 | 0 | Every focused execution passed, including both endpoint recording orders. |

## Full regression and build

| Measurement | Starting commit | Current changes |
|---|---:|---:|
| Discovered test nodes | 1,100 (retained prior discovery) | 1,119 |
| Executed | 1,108 | 1,127 |
| Passed | 1,108 | 1,127 |
| Failed | 0 | 0 |
| Skipped | 0 | 0 |

Both local full executions used seed `12345` and xUnit CTRF output. The current report and baseline are retained in the session-local evidence directory. The repository's `.github/scripts/compare_test_results.py` was executed using the available session-local Python interpreter: `Baseline: 1108 tests, 1108 passed`; `Current: 1127 tests, 1127 passed`; **`No previously passing tests regressed or disappeared.`**

A serial `dotnet build src\AIOrganizationPlatform.slnx --no-restore -t:Rebuild -v:minimal` succeeded with 0 errors and 34 existing xUnit analyzer warnings; no warnings were emitted for the changed files. `git diff --check` passed. The full suite includes the existing SRC-005 conflict-order tests, R3 provenance and historical authorization tests, R2 negative-retention tests, duplicate financial and missing-result handling, and endpoint and runtime behavior tests.

## Network isolation and expenditure

[GitHub CI run 44](https://github.com/kryptonian001/ai-organization-platform/actions/runs/49195798739) was verified successful for starting commit `f901b35047f04b39f9c026083ccf07dd6fda5ac9`. Its job reports successful network-isolated discovery, baseline and current runs, and comparison; the CI comparator reported 1,104 previous and 1,108 current passing executions. This evidence predates SRC-006 and **does not validate the present uncommitted changes**.

The SRC-006 executions were on Windows without process-level network isolation. No external provider request was intentionally initiated; tests use synthetic or mock providers. Authorized expenditure is `$0.00`, and no provider API expenditure was incurred. Independent external-request telemetry is unavailable, so zero external traffic is not independently established. A network-isolated CI run of these changes remains necessary after separate authorization to commit and push. No commit, push, merge, or deployment was performed.

## Performance and remaining limitations

- Each cost request now snapshots and scans all process-local usage, groups the supplied usage by request identity, and retains groups in memory before selecting and sorting matches. Time and memory therefore grow with the full available usage population rather than just the requested execution; no performance benchmark or production-scale bound was established.
- The usage snapshot and financial snapshot are captured separately, not atomically. Concurrent recording can change the evidence between snapshots. This is process-local, in-memory reporting; it does not provide durable, distributed, atomic, invoice-reconciled, or complete-accounting guarantees.
- The aggregator can detect only duplicate usage supplied to it. Incomplete recorder state, other processes, or a future caller's prefilter can still conceal evidence. Recorded conflicting usage is rejected, not reconciled.
- The established predecessor financial and provider-evidence limitations remain. No pricing, retention, reconciliation, or authorization scope was expanded.

## Recommendation

The local correction and deterministic red-green/full-regression evidence are complete. **Do not recommend independent acceptance yet:** the required network-isolated verification for the SRC-006 changes remains outstanding, followed by independent review. No new test infrastructure or production abstraction was introduced.
