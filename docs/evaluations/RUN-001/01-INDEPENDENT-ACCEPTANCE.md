# RUN-001 — Independent acceptance evaluation

**Issue:** [#35 — Employee Execution Context](https://github.com/kryptonian001/ai-organization-platform/issues/35)  
**Branch at evaluation start:** `feature/RUN-001`  
**Accepted starting main:** `9c52583761a31043d2ef6b2d6304ae86fdee71ef`  
**Accepted CI:** [#139](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50589402589)  
**Implementation SHA:** **Unavailable. No implementation commit exists at the branch tip.**  
**Disposition: BLOCKED — PRECONDITIONS NOT MET**

## Conclusion

The working tree contains a RUN-001 implementation and test changes, but they are uncommitted. At evaluation start, both local `HEAD` and `origin/feature/RUN-001` pointed to the accepted starting SHA `9c52583761a31043d2ef6b2d6304ae86fdee71ef`. The implementation cannot be assigned an exact commit SHA without committing code, which is outside the evaluator's authority. I did not commit, stage, or push implementation changes, and did not dispatch CI against a different revision.

I inspected the local implementation and test changes, verified the accepted CI #139 metadata and artifact, and built the current working tree successfully. The candidate tests were **not run**. Consequently, the required exact-candidate network-isolated workflow, its result counts, and the identity-multiplicity comparison against CI #139 are unavailable. The expected 1,421 passing executions is a projection, not evidence. This precondition alone prevents acceptance; the table below records source-inspection findings without representing them as exact-SHA test results.

No live or billable provider request was made. Authorized API expenditure remains **$0.00**. No merge or issue closure is authorized. Human approval remains required.

## Candidate state and validation boundary

At evaluation start, `git status` showed modified and untracked implementation/test files, including changes to `UsageExecutionContext`, `UsageTrackingChatClient`, WebAPI composition and development endpoints, delegation service/interface files, runtime contracts, and focused tests. The old delegation service/interface paths appeared deleted while replacements existed only as untracked files. This is a working-tree candidate, not an implementation commit. The branch and remote tip matched the accepted base; no candidate implementation SHA or pushed revision was available.

The full solution build of the current working tree succeeded. This is local build evidence only: it is not an execution of CI #139's network-isolated workflow, does not prove zero build warnings against the exact candidate SHA, and does not establish that any candidate test passed. No test command or provider request was run in this evaluation.

The existing `.github/workflows/ci.yml` supports `workflow_dispatch`, checks out the selected revision, builds baseline/current solutions, executes test discovery and runs under `.github/scripts/isolated-dotnet.sh`, then compares CTRF passing test-name multiplicities with `.github/scripts/compare_test_results.py`. Dispatching it against `feature/RUN-001` now would test the accepted base rather than the uncommitted implementation, so I did not do so.

## Acceptance matrix

Results marked **Source pass; execution unverified** are based on inspection of the local, uncommitted working tree. They must be revalidated against the exact committed candidate. **Blocked** means the required candidate-specific evidence cannot be established until implementation is committed and pushed.

| # | Acceptance requirement | Result | Evidence / qualification |
|---:|---|---|---|
| 1 | Reuse `UsageExecutionContext`, not a competing ambient execution context. | **Source pass; execution unverified** | `Agents.Runtime/Context/UsageExecutionContext.cs` adds advisory origin to its existing AsyncLocal state and retains the existing scope mechanism. No second ambient execution context was found in the candidate changes. |
| 2 | Preserve financial execution and assignment correlation contracts. | **Source pass; execution unverified** | Existing `UsageExecutionContextSnapshot` execution/assignment fields remain the correlation payload. `UsageTrackingChatClient` records and provider authorization continue to consume that snapshot; the new employee context returns its correlation. Candidate test execution is unavailable. |
| 3 | Authenticated ingress takes the initiating principal from the actual ASP.NET Core principal. | **Source pass; execution unverified** | Development endpoint handlers pass `HttpContext` to `CreateAdvisoryOrigin`; it reads `HttpContext.User`, requires authenticated identity and the fixed operator subject. `Program.cs` retains authentication/authorization middleware, and endpoint groups require the local-operator policy. The existing authentication tests remain in the test tree; candidate run unavailable. |
| 4 | Purpose is server-selected, not caller/model supplied. | **Source pass; execution unverified** | The incident and delegation endpoint handlers select their respective `AdvisoryExecutionPurpose` constants. The request contracts passed to those handlers contain objective/incident input, not an origin or purpose field. The service overload accepts an origin from its caller, so its trust depends on its caller; HTTP ingress constructs it server-side. |
| 5 | Resolve exact registered employee identity using active directory plus independent approved mapping. | **Source pass; execution unverified** | `EmployeeExecutionContext` resolves the keyed registration through `EmployeeIdentityBinding.ResolveActive`, the active `EmployeeDirectory`, and `BudgetIdentityMapping`. WebAPI startup validates directory-to-mapping consistency; tests cover exact keys, inactive employees, and employee/organization mismatch. Mapping identity remains distinct from directory lookup. |
| 6 | Nested assignments inherit only the same execution's trusted advisory origin. | **Source pass; execution unverified** | `BeginScope` retains origin only when the parent execution ID equals the new execution ID. Delegation assignments use the existing execution/assignment scope. Focused scope tests assert inheritance and restoration; they have not run on this candidate. |
| 7 | Isolate different executions; restore scopes; support concurrency. | **Source pass; execution unverified** | Scope disposal restores the captured prior AsyncLocal state. Focused tests cover different execution IDs, `await`, restoration, and concurrent origins. Runtime result is unavailable. |
| 8 | Every actual keyed tracked client invokes using its bound employee context. | **Source pass; execution unverified** | WebAPI's keyed `IChatClient` registration supplies the keyed `IEmployeeExecutionContext` to `UsageTrackingChatClient`. Invocation captures and compares registered key, employee ID, and organization before creating/dispatching the provider request, then uses the bound correlation. Other unit fixtures with no employee context retain the legacy correlation-only path; they are not the production keyed registration. |
| 9 | Identity mismatch blocks both streaming and non-streaming before synthetic dispatch. | **Focused test present; execution unverified** | `MismatchedEmployeeContextCannotDispatch` has both streaming values and asserts `InvalidOperationException` plus zero transport sends. The invocation obtains/validates context before provider enumeration/dispatch. The two test instances were not run. |
| 10 | Authenticated MAF incident workflow correlates initiating principal and execution for all four employees. | **Integration test present; execution unverified** | The changed actual-WebAPI synthetic billing integration test posts through the operator-authenticated HTTP client, exercises the incident endpoint, captures keyed contexts at transport dispatch for SRE, SoftwareEngineer, QAEngineer and CTO, and asserts employee identity, common execution ID, operator principal and server-selected purpose. No exact-CI run is available. |
| 11 | Actual delegation preserves employee, execution and assignment correlation through CTO planning, employee assignment and CTO assessment. | **Integration test present; execution unverified** | The changed HTTP/MAF synthetic integration test exercises the delegation endpoint and records CTO → SRE → CTO context. It asserts common execution/principal/purpose, exact employee keys, no assignment on planning/assessment, and the assignment ID on SRE. The focused case uses one employee assignment; broader multi-assignment behavior is covered by existing tests but is not run here. |
| 12 | Work-item and actionable resource authority remain absent; context grants no permission or operational authority. | **Source pass; execution unverified** | `EmployeeExecutionSnapshot` reports null work-item/resource IDs and `HasResourceAuthority == false`; focused assertions check these values. No permission-grant, durable work-item, or operational-tool authorization path was added in the inspected changes. This is advisory context, not an authorization decision. |
| 13 | No test fixture fabricates trusted authentication origin for correlation-only legacy calls. | **Source pass; execution unverified** | `AgentTestFixture` continues using correlation-only scopes. `SyntheticUsageExecutionContext` delegates advisory scopes and returns no origin for its synthetic correlation-only fallback. A focused test directly constructs a synthetic origin to test scope behavior; that is not a fixture injecting authentication origin into legacy calls. |
| 14 | Preserve existing test identities and original assertions. | **Source inspection only; execution blocked** | The inspected diff adds focused tests/assertions and does not show removal of the pre-existing workflow/delegation assertions. The accepted baseline inventory has 1,409 passing instances. Without candidate CTRF output, test identity multiplicity preservation cannot be independently established. The comparator cannot assess whether assertions retain equivalent semantics. |
| 15 | Preserve SEC-001 authentication, provider dispatch, financial authorization and reservation controls. | **Source pass; execution unverified** | Authentication/authorization registration, endpoint policy, provider authorization construction, existing financial/reservation services and terminal gate were not replaced in the inspected change. The new employee identity check is before dispatch. The candidate has not executed the full regression/security suite; behavior preservation is therefore not independently verified. |

## Architectural alignment and boundaries

The design follows ARCH-007's separation of MAF orchestration from organization-owned identity and policy: MAF remains the execution framework, while trusted employee identity and advisory correlation are supplied by application/runtime code. It aligns with SEC-GOV-001's distinction between correlation and authorization: this context does not create permissions, bind an actionable resource, or make model output an authority. Existing financial authorization remains a separate provider-request authority and must not be bypassed by execution context.

The candidate reuses the established financial identity mapping to independently check employee-directory identity. Its advisory purpose is set by server endpoint code; model/request content is not treated as identity. The current context deliberately leaves work-item and resource values absent. These are appropriate constraints for the advisory workflow, not evidence of future operational authorization, durable work tracking, or action safety.

The delegation service/interface files are relocated into a nested namespace/path in the working tree. In-repository call sites were updated and the local solution builds; external source compatibility was not evaluated. This does not change the stated correlation result but is a scope/compatibility qualification for human review.

## Focused test evidence

The working tree contains six focused `AdvisoryExecutionContextTests`, including same-execution inheritance, different-execution isolation, correlation-only no-origin, await flow, concurrent isolation, and invalid-purpose rejection. It adds four employee identity binding cases for registered roles, several invalid key cases, inactive employee denial, and employee/organization mismatch cases. The changed billing acceptance test adds four keyed-identity theory instances and two streaming/non-streaming mismatch theory instances, and extends two actual WebAPI synthetic workflow/delegation tests to assert origin and employee correlation.

Existing `UsageExecutionContextTests`, delegation execution/order tests, `DelegationUsageIntegrationTests`, and local-operator authentication tests remain present. These are source/test inventory observations, not pass claims. **No candidate test result is available.** The current-tree solution build succeeded; test execution and CI acceptance remain blocked.

## Exact accepted CI #139 evidence

GitHub metadata confirms CI #139 completed successfully for branch `main`, `headSha` `9c52583761a31043d2ef6b2d6304ae86fdee71ef`. Its artifact is `ci-evidence-50589402589-1` (artifact ID `17350598287`, SHA-256 `6b2813af5b090a481a45320063bf3c1888b3545c27ae6f876222c440114469c5`). The downloaded artifact's current and baseline CTRF reports each contain **1,409 passed, 0 failed, 0 skipped**; its recorded selected baseline commit is `1c69081ace4fbb682cce67e4581142b221f4b891`. Running the repository's unchanged comparator on those two reports produced:

```text
Baseline: 1409 tests, 1409 passed
Current: 1409 tests, 1409 passed
No previously passing tests regressed or disappeared.
```

This confirms the accepted starting revision's CI evidence. It is not a run of the RUN-001 implementation. The user-provided accepted CI summary records zero build errors and 34 existing warnings; this review did not reinterpret those baseline values as candidate build evidence.

## Candidate regression comparison and deficiencies

| Required evidence | Status |
|---|---|
| Exact implementation commit SHA | **Unavailable:** implementation is uncommitted. |
| Implementation pushed to `feature/RUN-001` | **No:** remote branch still points to the accepted starting SHA at evaluation start. |
| Independent `workflow_dispatch` against candidate SHA | **Not run:** no candidate SHA exists; dispatching the current ref would test the wrong tree. |
| Candidate isolated execution counts | **Unavailable:** candidate tests were not run. |
| 1,409-to-candidate unchanged-name/multiplicity comparison | **Not performed:** no candidate CTRF report exists. |
| Expected 1,421 passing executions | **Unverified expectation only:** do not treat a projected total as regression evidence. |
| Live provider/API expenditure | **0 requests / $0.00:** no test/provider request was run. |

The central deficiency is procedural and blocks this evaluation: the implementation is not committed or pushed, so the exact revision and its network-isolated evidence cannot be bound together. Source inspection and a successful local build cannot close this gap. Human review should require the developer to commit/push the implementation, then independently dispatch the unchanged workflow against that exact SHA and compare its full passing-identity multiplicities with CI #139. Any difference must be assessed by identity/status and not by total count alone.

## Final recommendation

**BLOCKED — PRECONDITIONS NOT MET.** The local source inspection is encouraging but cannot establish acceptance without a committed and pushed implementation SHA, exact-SHA network-isolated test run, and unchanged test-identity multiplicity comparison. Only this evaluation document is in scope for the evaluator's commit/push. Do not merge or close issue #35; await human approval after the missing evidence is supplied.
