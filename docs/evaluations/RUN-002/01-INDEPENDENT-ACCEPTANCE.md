# RUN-002 - Independent acceptance evaluation

- **Issue:** [#36 - Agent Execution Lifecycle](https://github.com/kryptonian001/ai-organization-platform/issues/36)
- **Evaluation date:** 2026-12-20
- **Implementation branch:** `feature/RUN-002`
- **Exact implementation SHA:** `fa368f91d3d4e14303edec4d0e6958f408fb540b`
- **Accepted starting main:** `fc73d50b91fda36918606aaeb0ad50d9f4d32d83`; [CI #148](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50666247551).
- **Disposition: REJECT — TARGETED CORRECTION REQUIRED**

## Summary and preconditions

The implementation is committed as `Implement RUN-002 agent execution lifecycle`, with the accepted main commit as its sole parent. Before evaluation changes, local `HEAD`, the remote `refs/heads/feature/RUN-002` queried with `git ls-remote`, and the GitHub commit API all resolved to the exact implementation SHA above. The working tree was clean. The evaluation document is separate from the implementation and is the only evaluator-authored repository change.

A successful delegation returns `Status = "Completed"`, but its lifecycle classifier compares the value with `"Complete"`. Consequently every successful delegation is recorded as terminal `Failed` with reason `UnsuccessfulResult`, contradicting the returned response and the required lifecycle. This is a material correctness defect despite passing tests. A human implementation correction and a new independent reevaluation are required; do not infer acceptance from the green test inventory.

## Acceptance criteria matrix

| # | Criterion | Assessment | Evidence and limitation |
|---|---|---|---|
| 1 | Running, Completed, Failed, Cancelled and AwaitingHuman states | **FAIL in composed behavior** | All five states and legal transitions exist, but successful delegation is classified as Failed, not Completed. The incident route classifies a successful result as Completed. |
| 2 | Reject illegal transitions and terminal modifications | **PASS** | Domain transition rules reject Running-to-Running, terminal rewrites, invalid reasons and AwaitingHuman-to-Running/Completed. Store rejects reused or unknown identities. Focused state tests pass in CI #150. |
| 3 | Immutable evidence correlated with execution and advisory origin | **PASS, process-local** | The immutable lifecycle state and immutable record snapshots retain execution ID, purpose and initiating principal; history is append-only inside the locked store and returned as a copy. Existing RUN-001 origin and execution IDs are reused. The legacy non-HTTP delegation overload legitimately has no advisory origin. Evidence is not durable. |
| 4 | One atomic active execution across both authenticated routes | **PASS, process-local** | Both routes call the singleton lifecycle runner/store. One lock protects start, active owner, history and terminal release. Actual-host test demonstrates active incident workflow rejecting delegation; reverse direction and multi-process behavior are not independently exercised. |
| 5 | AwaitingHuman holds slot; no approval or automatic resume | **PASS for lifecycle foundation** | AwaitingHuman is nonterminal; only cancellation is permitted from it. State tests verify that it blocks starts and cannot transition to Running or Completed. Neither current endpoint infers this state from model output; it is not an approval or resume mechanism. |
| 6 | Advisory completion distinct from independent acceptance/deployment approval | **FAIL in part** | No work acceptance or deployment approval is granted by completion, but successful delegation is incorrectly recorded Failed. The implementation is advisory only and does not establish independent QA or human release approval. |
| 7 | Failed state and original exception or failed result preserved | **PASS for examined failure paths** | Runner records Failed/ExecutionException and rethrows the same exception; failed delegation results remain returned with Failed/UnsuccessfulResult. If exceptional recording itself fails, the runner logs an error and rethrows the original exception, leaving the slot unreleased rather than claiming success. |
| 8 | Requested cancellation records Cancelled and prevents later trusted steps | **PASS for exercised delegation cases; workflow qualification** | Pre-cancellation prevents operation invocation; cancellation during an employee stops later assignments and final CTO assessment, and records Cancelled. The workflow passes the token into MAF, but no dedicated actual-host mid-workflow cancellation test establishes per-stage behavior if a component ignores cancellation. |
| 9 | Failure stops later assignments but allows final CTO assessment | **PASS** | Existing `DEL_REL_004_Failure_StopsLaterAssignments` asserts no engineer/QA invocations, two CTO invocations and the failure in the final CTO input; it passes in CI #150. |
| 10 | Competing request rejected before additional synthetic dispatch | **PASS for tested direction** | Actual WebAPI host holds a workflow send at a synthetic checkpoint; the competing authenticated delegation returns 409 and transport send count remains one. After release the original workflow completes with four total sends. |
| 11 | Actual WebAPI shares singleton lifecycle store | **PASS** | `Program.cs` registers `IExecutionLifecycleStore` and the runner as singletons; scoped delegation service and workflow route use that runner. The actual-host cross-route contention test independently exercises this composition. |
| 12 | Preserve paths, authentication, MAF, financial and provider protections | **PASS with stated qualifications** | Both routes remain in the authenticated `/test` group at their original paths; MAF sequential workflow is unchanged. Financial/provider files and configuration are unchanged and prior regression instances pass. This is synthetic and process-local evidence, not live-provider verification; successful delegation lifecycle evidence is defective as described above. |
| 13 | Preserve existing test identities and assertions | **PASS within comparator and diff scope** | Direct unchanged-comparator comparison against CI #148 preserves all 1,421 passing name/multiplicity instances. Inspection of all changed existing test files finds no removed original assertions; one unused import was removed and fixture wiring was added. Name comparison alone does not establish assertion or semantic equivalence. |
| 14 | No retries, scheduler, durable database, operational authority, approval bypass or unrelated expansion | **PASS by diff inspection** | Changes are confined to lifecycle/domain/store, composition, the two existing execution routes/services and focused tests. No dependency, configuration, CI, provider, financial or operational tool subsystem changes were introduced. |

## Architectural alignment and lifecycle evidence

ARCH-007 assigns lifecycle invariants to the domain and orchestration to application-owned services, retaining MAF as the agent/workflow mechanism. The implementation follows that shape: `ExecutionLifecycle` is domain-owned, `ExecutionLifecycleRunner` is application-owned, `InMemoryExecutionLifecycleStore` is infrastructure, and the WebAPI is the composition root. The success-classification defect prevents a correct application of those boundaries to delegation.

SEC-GOV-001 remains a design and activation gate, not evidence that generalized tool/resource authorization, durable audit, independent QA, exact human approval, or operational release has been implemented. AwaitingHuman does not confer any such authority. SEC-001's authenticated development route group remains in place. RUN-001's authenticated server-selected advisory origin and existing execution identity flow into the new evidence; correlation is not authorization. Existing reservation, settlement and provider dispatch protections remain separate authorities and are not replaced by lifecycle state.

The state transition table in `src\Organization.Domain\Executions\ExecutionLifecycle.cs` is Running -> Completed/Failed/Cancelled/AwaitingHuman, and AwaitingHuman -> Cancelled only. Completed, Failed and Cancelled are terminal. Reason/status compatibility is checked, timestamps do not move backward, and immutable snapshots preserve prior transitions. The store's lock encompasses identity admission, active-slot ownership, transitions and terminal release. Its history and active slot are in-memory only, with no cross-process coordination, restart recovery, retention bound, or durable audit guarantee.

## Finding F-01 - Successful delegations receive failed lifecycle evidence

**Severity: material acceptance failure.** In `src\Organization.Application\Services\Delegation\DelegationService.cs:147-166`, the constructed `DelegationResult.Status` is either `"Failed"` or `"Completed"`, while the classifier tests `result.Status == "Complete"`. Thus both values enter the Failed branch, and `ExecutionLifecycleRunner` records `Failed` / `UnsuccessfulResult`; the HTTP response can simultaneously report `"Completed"`. This affects successful plans with assignments as well as no-delegation plans. The lifecycle record is terminal and cannot be corrected by a later transition. Incident-workflow success is classified separately and is not affected by this specific mismatch.

The existing success tests, including `ExecuteAsync_ValidPlan_CompletesAssignments` and `ExecuteAsync_NoDelegation_InvokesOnlyCto`, assert the response but not the corresponding lifecycle. New lifecycle runner tests use a supplied classifier and likewise do not exercise delegation's classifier. Therefore the full green inventory does not detect the defect. Targeted human correction should classify the actual success value consistently, then add deterministic checks that correlate the returned execution ID and successful result with `Completed` / `AdvisoryCompleted` for delegation, while preserving Failed and cancellation behavior and the original response contract. Re-run independent exact-revision CI and regression comparison after the correction.

## Actual-host concurrency and zero-additional-send evidence

`tests\AgentEvaluationTests\Financial\PricingMetadata\BillingMetadataApplicationAcceptanceTests.cs:1092-1193` uses the real WebAPI composition and authenticated synthetic clients. It starts the incident workflow, pauses its first synthetic terminal transport send, verifies one send and a Running record, then submits a delegation request. The response is 409 Conflict, the send count stays at one, and no competing lifecycle record is created. After release the workflow responds OK, sends total four and the original lifecycle is Completed. This passing CI test demonstrates zero *additional synthetic sends* for that direction, not zero sends by the already active workflow. The opposite contention direction and a same-route race are supported by the shared lock and runner source but lack an equivalent dedicated actual-host send-count test.

## Exception and cancellation evidence

`ExecutionLifecycleRunnerTests.ExecutionExceptionIsRetainedAndPropagated` asserts the exact exception object is propagated and the record is Failed/ExecutionException. Existing delegation failure tests assert failed assignment result preservation, stop-before-later-assignments, and the permitted final CTO advisory assessment. Planning and assessment exceptions are propagated and record Failed. `PreCancelledExecutionDoesNotInvokeOperation` asserts zero operation invocations and Cancelled. `DEL_REL_005_Cancellation_StopsExecution` cancels during SRE execution, verifies no SoftwareEngineer call or final CTO assessment, observes the propagated cancellation, and checks Cancelled/Cancellation. These are deterministic synthetic cases; they do not prove behavior of an uncooperative component or all cancellation timing windows.

## CI and independent regression comparison

The evaluator independently dispatched the existing workflow for the verified branch. GitHub rejected a direct raw-SHA dispatch with HTTP 422 (`No ref found`); dispatching the unchanged branch resolved to the exact implementation SHA. The independently dispatched [CI #151](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50694918501), event `workflow_dispatch`, remained queued with no jobs at this update. Its eventual result is not claimed.

As an independent alternative, the evaluator explicitly reran the original exact-SHA candidate push workflow, [CI #150 attempt 2](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50694789668/attempts/2). Its event remains `push`, not `workflow_dispatch`; the rerun was initiated by the evaluator. The exact implementation SHA was retained and all workflow steps succeeded, including comparator verification and isolated baseline/current discovery and tests. The selected baseline was the accepted `fc73d50b91fda36918606aaeb0ad50d9f4d32d83`. The current CTRF report records **1,433 passed, 0 failed, 0 skipped**; baseline records **1,421 passed, 0 failed, 0 skipped**. This is exactly 12 additional passing executions, counted from actual report identities and multiplicities. The candidate solution build had **0 errors and 35 warnings**, compared with **0 errors and 34 warnings** for the selected baseline. The additional diagnostic is `xUnit2031` in `tests\AgentEvaluationTests\Runtime\ExecutionLifecycleTests.cs:254`, concerning filtering before `Assert.Single`; it is not evidence that the original 34 warnings changed.

I downloaded CI #148's **current** CTRF report and independently rerun CI #150 attempt 2's **current** CTRF report, then directly ran the repository's unchanged `.github\scripts\compare_test_results.py` against those two reports. It produced:

```text
Baseline: 1421 tests, 1421 passed
Current: 1433 tests, 1433 passed
No previously passing tests regressed or disappeared.
```

The comparator counts passed test names and their multiplicities. It does not compare assertion contents or establish behavior outside executed tests. The CI #148 artifact is `ci-evidence-50666247551-1` (ID `17382019483`, expires 2027-01-19); the independently rerun artifact is `ci-evidence-50694789668-2` (ID `17393788127`, SHA-256 `8be3c79799e089bc98758ba259070a3cce47046c724bd02a41d2589cbc28ae6c`, expires 2027-01-19). Their retention is finite. The workflow, comparator and isolation script are unchanged from the accepted starting main. Test discovery and execution use a fresh network namespace with loopback only and fail if routes exist; setup, restore and build are outside that namespace. No live provider request was made and authorized external API expenditure is $0.00; provider billing telemetry was not independently inspected.

## Findings, limitations and final disposition

- **F-01 requires targeted correction:** successful delegation is incorrectly and irreversibly recorded Failed, even while the returned result says Completed.
- The separate independent workflow dispatch #151 remained queued at this update. The independently initiated exact-SHA rerun #150 attempt 2 completed successfully; it is a rerun of a push event, not a completed workflow-dispatch event.
- One new analyzer warning increases the candidate build total from 34 to 35; no build errors occurred.
- Cross-route actual-host concurrency has direct zero-additional-send evidence only for workflow-first/delegation-second. Cancellation has direct lifecycle/no-next-step evidence for delegation; mid-workflow cancellation at each MAF stage is not separately proven.
- In-memory history and the active slot disappear on restart and do not coordinate application instances. No durable audit, work acceptance, approval, operational action, production readiness or live-provider behavior is established.

**REJECT — TARGETED CORRECTION REQUIRED.** The human developer retains implementation authority. Do not merge this branch or close issue #36; await human approval and a separately authorized correction and reevaluation.
