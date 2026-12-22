# RUN-008-R1 Independent Acceptance Reevaluation

## Disposition

**ACCEPT WITH DOCUMENTED QUALIFICATIONS**

The RUN-008 implementation is accepted after the two authorized RUN-008 test corrections. The corrected revision passes the exact-SHA isolated CI acceptance inventory and preserves every baseline passing identity and multiplicity.

## Exact Evaluated Revision

- Branch: `feature/RUN-008`
- Original implementation SHA: `0efecca2014bc37a04ee37a05521e3eaf35b9eca`
- Corrected implementation SHA: `b0d2e52215e8b480edf7e020d68b986c56e60fbe`
- Remote `origin/feature/RUN-008`: `b0d2e52215e8b480edf7e020d68b986c56e60fbe`
- Precondition status: committed and pushed
- Working-tree scope during reevaluation: clean corrected implementation commit

The corrected commit `b0d2e52215e8b480edf7e020d68b986c56e60fbe` changes only `tests/AgentEvaluationTests/Runtime/ExecutionAuditTests.cs`. Evaluation documentation was committed separately. No production source, dependency, configuration or workflow file is changed in the corrected implementation commit.

## Independent CI Evidence

- Workflow: `Continuous integration` / `.github/workflows/ci.yml`
- Independent run: `50942177749`
- Event: `workflow_dispatch`
- Independent run head SHA: `b0d2e52215e8b480edf7e020d68b986c56e60fbe`
- Artifact: `ci-evidence-50942177749-1`
- Baseline CI: #179, run `50931579034`
- Baseline SHA: `faf8e3b0ecb5fc00880398b98920c1b8907f71b1`
- Network isolation: repository isolated-dotnet runner used by the workflow
- Live provider requests: none

The independent run completed successfully. The build completed twice with 34 warnings and 0 errors. The isolated baseline test run passed 1,450 tests with 0 failures and 0 skips. The isolated corrected test run passed 1,456 tests with 0 failures and 0 skips.

## Targeted Correction Findings

### F1 - Cancellation and clock rollback

`RUN_AUDIT_003_CancellationAndClockRollbackPreserveOrdering` now uses `Assert.Collection` for the historical snapshot containing exactly two assignments.

Verified behavior:

- Exactly two collection items are required.
- The first item has the original first assignment identity and `WorkAssignmentStatus.Running`.
- The second item has the original second assignment identity and `WorkAssignmentStatus.Planned`.
- The existing clock rollback, ordering, cancellation, terminal-state and snapshot assertions remain intact.

### F2 - Sensitive payload projection

`RUN_AUDIT_006_AuditProjectionExcludesSensitivePayloads` now sorts both the exact assignment property-name allowlist and the actual JSON property-name collection with `StringComparer.Ordinal`.

Verified behavior:

- The exact allowlist remains complete: `AssignmentId`, `AssignedByEmployeeId`, `EmployeeId`, `Sequence`, and `Status`.
- No allowlist property was removed or relaxed to a subset.
- Sentinel exclusion assertions remain unchanged.
- Immutable earlier-report and later-report snapshot assertions remain unchanged.

### Scope Verification

Since implementation SHA `0efecca2014bc37a04ee37a05521e3eaf35b9eca`, remote changes are limited to:

- Evaluation documentation: `docs/evaluations/RUN-008/01-INDEPENDENT-ACCEPTANCE.md`
- The corrected authorized test file: `tests/AgentEvaluationTests/Runtime/ExecutionAuditTests.cs`

No production behavior or existing baseline test assertion was modified. The correction commit contains only the authorized test file.

## Regression Comparison

- Baseline executions: 1,450
- Baseline unique identities: 1,448
- Corrected executions: 1,456
- Corrected unique identities: 1,454
- Passing executions: 1,456
- Failed executions: 0
- Skipped executions: 0
- Missing baseline passing identities: 0
- Baseline multiplicity mismatches: 0
- All 1,450 baseline passing instances preserved: yes
- Build errors: 0
- Existing warnings: 34
- Newly introduced warning diagnostics: 0

The CI artifact regression comparator reported no previously passing test regressions or disappearances.

## Documented Limitations

- Audit history remains process-local in `InMemoryExecutionLifecycleStore`; it is not durable or independently tamper-proof storage.
- Lifecycle and usage snapshots are collected separately; this reevaluation does not claim a transactionally consistent cross-store snapshot while executions are active.
- Usage evidence does not independently establish network transmission, provider billing, successful model execution or authorization.
- Rejected admission and assignment operations do not create successful audit events, but this does not establish comprehensive security-denial auditing.
- Human-review evidence does not establish a recorded approval, notification or release decision.
- This reevaluation does not certify the entire SEC-008 security audit scope.
- Authorized synthetic behavior and the observed $0.00 expenditure are not independently verified account billing.

## Final Acceptance Recommendation

**ACCEPT WITH DOCUMENTED QUALIFICATIONS**

RUN-008-R1 is accepted for the targeted reevaluation scope. The exact corrected revision satisfies 1,456 passed, 0 failed, 0 skipped, complete baseline passing-instance retention, 0 build errors and the existing 34-warning baseline without new warning diagnostics.

Do not merge the branch or close issue #42 or SEC-008 issue #81 based on this report. Human approval is required.
