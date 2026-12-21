# RUN-003 - Independent Targeted Correction Acceptance

- **Status:** Submitted for human approval
- **Evaluation scope:** RUN-003 targeted lifecycle admission correction only
- **PR:** [#143](https://github.com/kryptonian001/ai-organization-platform/pull/143)
- **Starting merge:** `bda71ff851a04c04e71b63f6bc08d2043467a79b`
- **Evaluated head:** `b23089684b46b5d1b48e14a486a23a59bc215da8`
- **Issue:** [#37](https://github.com/kryptonian001/ai-organization-platform/issues/37)

## Disposition

**The targeted correction passes the RUN-003 acceptance criteria at the evaluated head and is submitted for human approval.** This evaluation does not merge PR #143 or close issue #37.

The result is limited to the identified lifecycle-admission defect. It does not authorize broader MVP scope, durable or distributed persistence, general authorization, work acceptance, production activation, or live-provider capability.

## Independent findings

### Exactly one work item per admitted execution

Passed.

- `IExecutionLifecycleStore.Start` now requires `WorkItemSeed` rather than accepting an omitted seed.
- `ExecutionLifecycleRunner.RunAsync` rejects a null work item before calling the store or invoking the operation.
- `InMemoryExecutionLifecycleStore.Start` validates purpose and origin, obtains the admission lock, rejects duplicate execution identity and competing active execution, creates the work item, and then inserts the work item and lifecycle history records.
- Assignment updates replace the work item associated with the execution identity; they do not create additional work items.
- Terminal transitions end the existing work item rather than creating a replacement work item.

The only implementation of `IExecutionLifecycleStore` in the repository is `InMemoryExecutionLifecycleStore`. Both current WebAPI admission paths supply `WorkItemSeed` values:

- Incident investigation: organization identity plus incident details.
- Delegation: organization identity plus request objective.

### Rejected admission leaves no orphaned state

Passed.

- Null seeds are rejected in both the runner and store before invocation or admission.
- Invalid seeds throw during `WorkItem.Create` before `_history`, `_activeExecutionId`, or `_workItems` is modified.
- Invalid purpose or mismatched origin is rejected before state mutation.
- Duplicate identity and active-slot rejection happen before work-item creation and state insertion.
- Null-seed, invalid-seed, duplicate-admission, and competing-active-execution tests confirm that no execution or work item remains after rejection.

### Duplicate work items cannot be created

Passed.

- `_history`, `_activeExecutionId`, and `_workItems` are checked and mutated under the same lock.
- A second `Start` for an existing execution is rejected before work-item creation.
- Tests verify an existing work item cannot be replaced after active admission or terminal completion.
- Assignment changes update the single work item for the existing execution identity.

### Existing valid WebAPI execution paths remain functional

Passed, within the acceptance scope.

The incident and delegation WebAPI paths continue to pass valid work-item seeds and lifecycle classification. The exact-head CI inventory passed the existing actual-host and workflow HTTP tests, including `WorkflowHttpIntegrationTests.IncidentEndpointCreatesAndReturnsCorrelatedExecution`, `WorkflowHttpIntegrationTests.IncidentEndpointRestoresContextWhenWorkflowFails`, and delegation/usage integration tests.

The working-tree solution build succeeded, and the focused runtime suite passed 21 of 21 tests.

### Baseline identities and multiplicities

Passed.

The exact PR-head artifact for CI run 50714522386 ran against baseline `bda71ff851a04c04e71b63f6bc08d2043467a79b`:

- Baseline: 1,438 test executions, 1,438 passed.
- Exact evaluated head: 1,444 test executions, 1,444 passed.
- The unchanged comparator reported no previously passing test identity or multiplicity lost.

An independent re-run of the unchanged comparator against downloaded raw CTRF reports produced the same result:

- Baseline 1,438 passed.
- Exact-head current 1,444 passed.
- No previously passing test identity or multiplicity missing or no longer passing.

### Exact-SHA isolated CI evidence

Passed.

- PR CI on push: [CI run 50714504075](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50714504075), exact head `b23089684b46b5d1b48e14a486a23a59bc215da8`, conclusion success.
- PR CI on pull request: [CI run 50714522386](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50714522386), exact head `b23089684b46b5d1b48e14a486a23a59bc215da8`, conclusion success.
- Each run produced a downloadable `ci-evidence` artifact containing CTRF, TRX, test output, discovery data, baseline commit, and comparator output.
- The artifact for CI # run 50714522386 has artifact digest `sha256:e601f14468c7dce05d954e21cee9c84d2447af41efe6ce5dd79ddaa9f4d2ad85`.
- The exact-head workflow ran baseline and current discovery and test execution with `.github/scripts/isolated-dotnet.sh`, using a fresh network namespace and loopback-only access. Restore and build occurred outside that isolation as specified by the repository workflow.

An independently dispatched baseline run [50712721859](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50712721859) at `bda71ff851a04c04e71b63f6bc08d2043467a79b` reported 1,438 passed in both its baseline and current reports and no regressions.

## Scope and limitations

- Evaluation covers only the public lifecycle admission correction and identified RUN-003 defect.
- It does not claim distributed or durable lifecycle persistence.
- It does not claim that work acceptance or production activation is implemented.
- It does not claim live-provider behavior or external API expenditure.
- CI isolates test execution networking, but NuGet restore and build actions run before the workflow isolation step; the evidence does not claim that setup or dependency download networking is fully disabled.
- GitHub artifact retention and SHA immutability are external availability limitations.
- The implementation and correction documentation were not modified during this evaluation.

## Final action

**PASS FOR HUMAN APPROVAL.**

PR #143 remains open. Issue #37 remains open. No merge or issue closure is authorized by this evaluation.
