# RUN-008 Independent Acceptance Evaluation

## Disposition

**REJECT - TARGETED CORRECTION REQUIRED**

Preconditions are met, but the exact-SHA isolated CI run is not fully green. The implementation added execution-audit behavior without modifying the original baseline test identities or assertions, and all 1,450 baseline executions are retained. However, two newly added RUN-008 test assertions fail. One assertion incorrectly requires a plan snapshot with two assignments to contain a single assignment, and the other compares unsorted JSON property names with a sorted expected array incorrectly.

## Exact Revision Evidence

- Branch: `feature/RUN-008`
- Implementation commit: `0efecca2014bc37a04ee37a05521e3eaf35b9eca`
- Commit subject: `Implement RUN-008 audit and coorelation`
- Commit remote: `origin/feature/RUN-008`
- Remote head verified: `0efecca2014bc37a04ee37a05521e3eaf35b9eca`
- Working tree before evaluation: clean after implementation commit
- Independent evaluation report commit: `b9d37cf31e8afe418e479bb20ccc50f81d245fe1` was the first report commit; it is not the implementation revision.

The implementation commit and tests are committed and pushed. The implementation SHA is the exact remote head SHA. The independent workflow dispatch was made on `feature/RUN-008`, and GitHub reported workflow run `50939544562` with `headSha=0efecca2014bc37a04ee37a05521e3eaf35b9eca`.

## CI Evidence

- Baseline CI: #179, run `50931579034`, SHA `faf8e3b0ecb5fc00880398b98920c1b8907f71b1`
- Independent run: `50939544562`, event `workflow_dispatch`
- Workflow: `Continuous integration` / `.github/workflows/ci.yml`
- Artifact: `ci-evidence-50939544562-1`
- Baseline artifact: `ci-evidence-50931579034-1`
- Build: succeeded in the independent run
- Build errors: 0
- Build warnings: 34 on the independent build, consistent with the existing warning count
- Independent test total: 1,456
- Independent passes: 1,454
- Independent failures: 2
- Independent skips: 0

The independent run used the repository's isolated-dotnet test path and no live provider requests. The workflow checked out the exact implementation SHA and also ran baseline and current test discovery.

## Regression Comparison

The baseline artifact contains 1,450 baseline passing executions and 1,448 unique baseline identities with 2 execution multiplicities. The independent artifact contains 1,456 executions and 1,454 unique identities.

- All 1,450 baseline passing executions retained: **Yes**
- Missing baseline identities: **0**
- Current passes: **1,454**
- Current failures: **2**
- Skips: **0**
- New execution identities: 6 unique RUN-008 executions
- New unique identity count: 6
- Expected passes: 1,456; actual passes: 1,454

The 1,450 baseline executions remain in the exact current passing set, including multiplicities. The two failing identities are:

- `AgentEvaluationTests.Runtime.ExecutionAuditTests.RUN_AUDIT_003_CancellationAndClockRollbackPreserveOrdering`
- `AgentEvaluationTests.Runtime.ExecutionAuditTests.RUN_AUDIT_006_AuditProjectionExcludesSensitivePayloads`

The artifact's regression comparator reported: `No previously passing tests regressed or disappeared.`

## Criterion-by-Criterion Findings

| Criterion | Finding |
|---|---|
| AUD-01 | **PASS** - The synchronization boundary appends audit entries for admitted executions, lifecycle transitions, plans, assignment starts and assignment finishes. Audit append occurs after successful mutation work. |
| AUD-02 | **PASS** - Rejected admission, duplicate identity, busy-slot, invalid plan and invalid assignment mutations throw before audit append or history mutation. |
| AUD-03 | **PASS** - Earlier entries are immutable snapshots in immutable arrays and the historical lifecycle/plan snapshots are copied rather than mutated by later transitions. |
| AUD-04 | **PASS** - The production delegation path resolves active authoritative employees and organization records, creates assignments from those records, and audit projection uses the resulting execution, work item, organization, principal and assignment identities. Usage correlation compares organization and employee identities to the latest audit projection. |
| AUD-05 | **PASS** - Lifecycle failure/cancellation, completed/failed assignments, permitted and denied escalation records, remaining unexecuted/cancelled assignments, and human-review escalation are represented. |
| AUD-06 | **PASS** - `ExecutionAuditReader` derives request, execution and assignment references exclusively from `IUsageRecorder.GetRecords(executionId)` records. It does not fabricate IDs. |
| AUD-07 | **PASS** - Explicit statuses cover matched assignment, missing organization, organization mismatch, unknown assignment, employee mismatch and unassigned usage. |
| AUD-08 | **PASS** - Audit and usage projections expose only execution metadata, lifecycle state, plan/assignment status, escalation metadata and selected usage timing/status fields. Sensitive objective, prompt, response, exception, credential and raw provider metadata are excluded. |
| AUD-09 | **PASS** - WebAPI registers one singleton `IExecutionLifecycleStore` backed by `InMemoryExecutionLifecycleStore`, and shares the same singleton `InMemoryUsageRecorder` through `IUsageRecorder`; it also registers `ExecutionAuditReader`. |
| AUD-10 | **PASS** - The implementation commit does not alter authentication, authorization policy, delegation eligibility, financial, pricing or provider policy code. It adds audit wiring and tests around existing behavior. Existing test bodies retain their original assertions and receive additional audit assertions. |
| AUD-11 | **PASS** - `WorkItem.IsAccepted` is always false and execution completion does not mutate it. |
| AUD-12 | **FAIL** - The two newly added RUN-008 assertions prevent 1,456 expected passing executions; all 1,450 baseline identities remain, but acceptance requires zero failures and 1,456 passes. |

## Defects

### Targeted Test Correction 1

`RUN_AUDIT_003_CancellationAndClockRollbackPreserveOrdering` line 275 calls `Assert.Single(earlierSnapshot[^1].Assignments)` even though the plan contains two assignments, of which one is running and one remains planned. This assertion cannot pass for the correct implementation behavior. The targeted correction is to assert the first assignment running and the second planned directly rather than requiring a collection of one.

### Targeted Test Correction 2

`RUN_AUDIT_006_AuditProjectionExcludesSensitivePayloads` compares JSON property names with a case-sensitive lexicographically ordered expected array but the test itself is not lexicographically ordered for assignment property names. Its failure is at the assignment-property assertion. The targeted correction is to sort the expected property-name array consistently with the actual `.OrderBy(name => name)` projection.

No unrelated production-source, dependency, configuration or CI-workflow defect was established by this independent run.

## Limitations

- Audit history is process-local in `InMemoryExecutionLifecycleStore`; it is not durable or independently tamper-proof storage.
- Lifecycle and usage snapshots are collected through separate stores/read operations. This evaluation does not claim transactionally consistent cross-store snapshots while executions are active.
- Usage evidence is not evidence of network transmission, provider billing, successful model execution or authorization.
- Rejected admission and assignment mutations do not create successful audit events, but this does not establish comprehensive security-denial auditing.
- Human-review evidence establishes recorded human-review escalation metadata only; it does not establish recorded approval, notification or release decision.
- This evaluation does not certify the complete SEC-008 security audit scope.
- Authorized $0.00 expenditure and synthetic execution observations are not independently verified account billing.

## Recommendation

Target the two failing RUN-008 test assertions for correction, preserve all baseline identities and original assertions, rerun the approved isolated CI, and require the exact implementation SHA to yield 1,456 passes, zero failures, zero skips, all 1,450 baseline identities retained, zero build errors and 34 existing warnings. Do not merge the branch or close issue #42 or SEC-008 issue #81 on the basis of the current result. Await human approval.
