# SEC-006 — Independent Acceptance Evaluation

## Disposition

**BLOCKED — PRECONDITIONS NOT MET.** No implementation revision is available for independent acceptance, and the required exact-revision network-isolated execution evidence does not exist. This is a precondition assessment, not an acceptance or a complete independent security review. It does not authorize implementation, production activation, deployment, merge, issue closure, or provider use. Await explicit human approval before any further action.

This evaluation session previously generated the uncommitted SEC-006 tests. Consequently its test authorship is not independent; a separate evaluator must assess the committed implementation and tests before acceptance.

## Revision and preconditions

- Repository: `kryptonian001/ai-organization-platform`; issue #79; assessment date: 2026-12-24.
- Accepted main baseline and local `HEAD`: `9e5c22587eb57d951e9d74a2d8c58cca18435f8b`. Remote `main` resolved to the same SHA.
- Local branch at assessment: `feature/SEC-006`; no corresponding remote branch was returned by `git ls-remote`. No committed or pushed SEC-006 implementation SHA was identified. `HEAD` is the accepted baseline, not an SEC-006 implementation revision.
- The acceptance register is present only as an untracked working-tree file. It contains each ID `APPROVAL_001` through `APPROVAL_015`; its provenance and contents are not committed at an implementation SHA.
- The working tree also contains untracked implementation and test files. The baseline-to-`HEAD` committed diff is empty. Therefore a complete baseline-to-implementation diff, exact remote SHA match, and absence of unauthorized changes cannot be established. Unsaved editor buffers are not reproducible source evidence.
- The baseline [CI #233](https://github.com/kryptonian001/ai-organization-platform/actions/runs/51663345306) succeeded at the accepted main SHA. Its retained artifact is `ci-evidence-51663345306-1`, artifact ID `17799569134`, GitHub-reported SHA-256 `d35c88ffcbaf3d529d8f54e5360ab7b72519c5d44c9c377e44d7bcc3709cb20a`. This is baseline evidence, **not** SEC-006 implementation evidence.

## Change inventory and preliminary observations

There is no committed SEC-006 change inventory to approve. The following local untracked paths were observed; their presence does not establish an authorized or immutable implementation:

| Working-tree path | Observed category |
|---|---|
| `docs/evaluations/SEC-006/00-ACCEPTANCE-CRITERIA.md` | Proposed acceptance register |
| `src/Organization.Domain/Security/HumanApproval.cs` | Approval domain implementation |
| `src/Organization.Application/Services/Security/HumanApprovalAuthority.cs` | Approval authority implementation |
| `src/Agents.WebAPI/Extensions/HumanApprovalEndpointExtension.cs` | Approval endpoint definitions |
| `tests/AgentEvaluationTests/Security/HumanApprovalDomainTests.cs` | Domain tests |
| `tests/AgentEvaluationTests/Security/HumanApprovalAuthorityTests.cs` | Authority tests |
| `tests/AgentEvaluationTests/Security/HumanApprovalApplicationTests.cs` | Actual-host application tests |

Two observations require attention in the eventual independent review; neither substitutes for an exact-SHA review or execution:

1. On-disk `DevelopmentEndpointExtension.cs` does not call `MapHumanApprovalEndpoints`; a separate unsaved editor buffer contains a call. A build or CI run from the persisted worktree cannot use that unsaved wiring. The human implementation owner must reconcile and commit the intended composition.
2. The uncommitted authority compares the **maximum** QA sequence to the maximum engineering sequence. A completed plan ordered QA, engineer, QA passes that particular check. The uncommitted test expects rejection when any QA precedes final engineering. This is a potential ordering defect if the criterion requires every QA assignment to follow final engineering; an independent evaluator must resolve that interpretation against the approved requirement and verify the actual committed behavior. No test execution establishes this observation.

This precondition assessment has not reviewed the complete implementation diff, all transitions, authentication provenance, test strength, concurrency outcomes, audit behavior, or existing test preservation. It does not determine whether unauthorized implementation changes exist.

## Acceptance matrix

All rows remain **BLOCKED / NOT EVALUATED**: none has both a committed implementation SHA and successful exact-SHA isolated execution. The summaries below identify the remaining verification, not proven behavior.

| ID | Criterion area | Required independent evidence |
|---|---|---|
| APPROVAL_001 | Pending, server IDs, target | Inspect creation and immutable binding; execute creation tests. |
| APPROVAL_002 | Authenticated local operator | Verify scheme provenance and every operation against forged principal/body inputs. |
| APPROVAL_003 | Allowlisted action; no deployment | Inspect reachable actions and test prohibited operations. |
| APPROVAL_004 | Exact target binding | Verify every field and unchanged state after mismatches. |
| APPROVAL_005 | Eligible delegation and engineering/QA | Verify lifecycle, current scope, role identities and ordering, including the preliminary ordering concern. |
| APPROVAL_006 | State transitions | Inspect and execute the full permitted/prohibited transition matrix. |
| APPROVAL_007 | Expiration and rollback | Verify inclusive boundary, non-extension and observed clock rollback. |
| APPROVAL_008 | Concurrent uniqueness and one-shot consumption | Inspect synchronization and assert exactly one authorized consumption, not merely an HTTP result. |
| APPROVAL_009 | Denied/replayed handoffs | Verify no extra authorized handoff after unknown, forged, mismatched or terminal requests. |
| APPROVAL_010 | Current authority revalidation | Inspect resource, lifecycle, organization and employee checks and stale-authority boundaries. |
| APPROVAL_011 | Audit correlation and failure ordering | Verify audit-before-mutation, failure behavior and correlation. |
| APPROVAL_012 | Pre-cancellation | Verify cancellation precedes state mutation and authorization. |
| APPROVAL_013 | Actual composition | Verify authentication, default-deny scope, no raw authority in DI and no agent approval tools. |
| APPROVAL_014 | Existing restrictions | Inspect the complete committed diff and regression evidence without weakening existing tests. |
| APPROVAL_015 | Baseline and new tests | Compare retained CTRF/TRX passing identities and multiplicities; require successful exact-SHA execution and warning parity. |

## CI and comparison status

The accepted baseline is reported as 1,822 passing instances, zero failures or skips, zero build errors and 34 existing warning identities. CI #233's successful status and artifact metadata were confirmed; this assessment did not independently download and compare its CTRF/TRX contents.

No SEC-006 implementation SHA exists to select for a workflow dispatch or exact-SHA run. Therefore no target CI number, target artifact, baseline-to-target comparator result, executed new-test count, target failure/skip count, or independent target warning comparison can be reported. Discovery alone would not satisfy execution. The preceding implementation session reported a local non-incremental build and 34 warning identities, but that result does not replace a committed exact-SHA build and isolated CI evidence. No unisolated tests or live provider calls were made during this assessment.

## Exclusions, limitations and next steps

The intended exclusions remain: production deployment; agent-controlled human approval; background-worker initiation; durable approval persistence; distributed approval coordination; real candidate artifact verification; independent QA-evidence validation; real repository operations; provider activation; approval-based automatic execution resumption; and new financial controls. Binding a supplied evidence digest is not independent proof of a candidate artifact or QA result. Process-local state is not durable or distributed, and an in-process service is not a security boundary against arbitrary trusted in-process callers; these limitations must be checked against the eventual implementation rather than presumed satisfied.

The human owner should resolve and commit the intended production composition, criteria and tests, push the implementation revision, and identify its exact SHA. A separate independent evaluator must then inspect the full committed diff, review potential defects and test-guard ordering, obtain successful network-isolated CI for that exact SHA, compare retained baseline and target CTRF/TRX identities and warning evidence, and issue a new disposition. No implementation or test changes are made by this report.

**Final disposition: BLOCKED — PRECONDITIONS NOT MET. Await explicit human approval.**
=======
**REJECT — TARGETED CORRECTION REQUIRED.** The committed implementation passes exact-SHA isolated CI but fails the requested engineering/QA ordering boundary. A completed plan can place QA before the final engineering assignment and still obtain approval by including another QA assignment afterward. Passing tests do not cover that interleaving. This assessment is not human approval and authorizes no merge, issue closure, deployment, provider activation, or real resource operation.

The prior blocked report was accurate for its earlier uncommitted state; its on-disk endpoint-wiring blocker is resolved at the evaluated SHA. This session authored an earlier version of the new tests, so it is not independent of their initial authorship. A separate read-only reviewer examined the committed production and test diff, including the guard trace; the CI and artifact comparison below was performed separately. A human or otherwise fully independent evaluator should verify the corrected revision.

## Revision, preconditions and evidence

- Repository: `kryptonian001/ai-organization-platform`; issue #79; evaluation date: 2026-12-24.
- Accepted baseline: `9e5c22587eb57d951e9d74a2d8c58cca18435f8b`, [CI #233](https://github.com/kryptonian001/ai-organization-platform/actions/runs/51663345306).
- Evaluated implementation: `d9197eecfb2deacfe6a9dd92151e1c0074b4346c`; local `feature/SEC-006` and remote `refs/heads/feature/SEC-006` matched exactly at review. Changes are committed in `fa7b5469294533b48ffc82cf8d5cab4d2b785acd` and its child `d9197eecfb2deacfe6a9dd92151e1c0074b4346c`. The working tree was clean before this documentation change. The committed register contains `APPROVAL_001`–`APPROVAL_015`.
- Exact-SHA [CI #236](https://github.com/kryptonian001/ai-organization-platform/actions/runs/51671871347) (run ID `51671871347`) succeeded. Its baseline selection is the accepted SHA above. Retained artifact `ci-evidence-51671871347-1`, ID `17803810324`, GitHub-reported SHA-256 `85817c67223d26ba48bd87ae3fb40c7080a1be24cf5b100a0a08c794161ce0d2`. Baseline artifact `ci-evidence-51663345306-1`, ID `17799569134`, reported SHA-256 `d35c88ffcbaf3d529d8f54e5360ab7b72519c5d44c9c377e44d7bcc3709cb20a`.
- Complete committed diff was examined. No financial, dependency, configuration, CI, provider or deployment implementation changes were identified. The prompt-injection test route expectation changed as necessary for the new routes; this is outside the earlier tests-only instruction restricting changes to three files, although the present evaluation request does not independently establish authorization for that exception. No existing test or theory row was removed; the old exact two-route assertion was replaced with the exact expanded route list. Human confirmation of that scope exception is required.

## Complete baseline-to-implementation inventory

| Path | Change |
|---|---|
| `docs/evaluations/SEC-006/00-ACCEPTANCE-CRITERIA.md` | Adds acceptance register and exclusions. |
| `docs/evaluations/SEC-006/01-INDEPENDENT-ACCEPTANCE.md` | Adds prior blocked assessment, superseded by this report. |
| `src/Agents.WebAPI/Extensions/DevelopmentEndpointExtension.cs` | Constructs the authority locally and maps approval endpoints in the authenticated development group. |
| `src/Agents.WebAPI/Extensions/HumanApprovalEndpointExtension.cs` | Adds five authenticated approval endpoints. |
| `src/Organization.Application/Services/Security/HumanApprovalAuthority.cs` | Adds process-local approval policy, transitions and auditing. |
| `src/Organization.Domain/Security/HumanApproval.cs` | Adds target validation, immutable records and transition rules. |
| `tests/AgentEvaluationTests/Security/HumanApprovalDomainTests.cs` | Adds domain cases. |
| `tests/AgentEvaluationTests/Security/HumanApprovalAuthorityTests.cs` | Adds authority, policy, cancellation, audit and concurrency cases. |
| `tests/AgentEvaluationTests/Security/HumanApprovalApplicationTests.cs` | Adds actual-host OpenAI/Ollama composition tests. |
| `tests/AgentEvaluationTests/Security/PromptInjectionApplicationTests.cs` | Updates exact allowed POST-route expectation for approval routes. |

## Executed evidence and warning comparison

CI #236's workflow uses `.github/scripts/isolated-dotnet.sh` for both discovery and execution, with a fresh network namespace, loopback and route checks. Restore and build are outside that namespace; this is not physical isolation evidence for an application deployment. No test or live-provider request was executed for this evaluation; retained artifacts and logs were analyzed.

| Evidence | Baseline CI #233 current | CI #236 baseline | CI #236 implementation |
|---|---:|---:|---:|
| Discovery rows | 1,814 | 1,814 | 1,999 |
| CTRF and TRX executed / passed | 1,822 / 1,822 | 1,822 / 1,822 | 2,007 / 2,007 |
| Failed / skipped / other | 0 / 0 / 0 | 0 / 0 / 0 | 0 / 0 / 0 |
| Build warnings / errors | 34 / 0 | 34 / 0 | 34 / 0 |

Discovery rows are not execution instances: some theories expand at execution. Independent multiset comparison of passed CTRF names showed zero lost identities or multiplicities from CI #233 to either CI #236 baseline or implementation, and 185 added passed instances: 83 domain, 71 authority and 31 application. TRX counters independently report 2,007 executed and passed. CI's retained `regression.txt` also reports no prior passing tests regressed or disappeared. This identity comparison does not prove assertion equivalence or completeness.

Normalized warning identity comparison (source path, line, column, code and diagnostic message) between retained #233 and both #236 builds found 34 distinct identities in each and no additions or removals. Both complete solution builds in #236 report zero errors. An earlier [CI #235](https://github.com/kryptonian001/ai-organization-platform/actions/runs/51668745782) failed at the earlier implementation SHA and is not the evaluated run.

## Material deficiency: QA ordering and test blind spot

`HumanApprovalAuthority.GetAuthorityDenialReason` (`src/Organization.Application/Services/Security/HumanApprovalAuthority.cs:327-355`) rejects when the **maximum** QA sequence is less than or equal to the maximum engineer sequence. Consider a completed, correctly bound sequence engineer(1), QA(2), engineer(3), QA(4): all assignments are complete, both trusted roles are present, identities match, and max QA 4 > max engineer 3. The authority therefore admits the target although QA(2) precedes final engineering(3), contrary to the requested QA-after-final-engineering boundary. This conclusion is a source-level counterexample, not a separately executed test. The scope change noted above is also unresolved for human approval.

The passing `qa-first` case is QA(1), engineer(2), and the passing `qa-before-final-engineering` case is engineer(1), QA(2), engineer(3). Both reach `ApprovalRoleBindingMismatch` specifically through the ordering guard, because max QA is below max engineer; no unrelated earlier denial explains their success. Neither includes a later QA that masks the early QA. The regression should construct an eligible interleaved plan, assert the exact ordering denial, unchanged approval state and no authorized handoff, and verify any allowed repeated-role ordering. No implementation or test correction is made by this evaluation.

## APPROVAL_001–015 matrix

PASS means the reviewed source and the stated exact-SHA tests support the narrow criterion, subject to the limitations below; it does not imply operational activation. All referenced new test classes ran in CI #236.

| ID | Finding | Result |
|---|---|---|
| APPROVAL_001 | Create produces pending record with server-generated approval/action IDs, immutable target record and 15-minute fixed expiry; authority/domain tests inspect values and audit. | PASS |
| APPROVAL_002 | HTTPS `LocalOperator` policy and explicit scheme authentication plus exact subject gate all five endpoints; invalid credentials and forged body fields are covered. An approval-specific fabricated `HttpContext.User` test is absent; source explicitly authenticates the scheme. | PASS, test qualification |
| APPROVAL_003 | Target validation allows only `ReleaseHandoff`; consumption emits authorization rather than performing deployment. No deployment route or action is introduced. | PASS |
| APPROVAL_004 | Target record equality includes action, organization, execution, repository, base, candidate and evidence; each field is varied independently at approval and consumption, followed by valid transitions. | PASS |
| APPROVAL_005 | Lifecycle, origin, purpose, scope, completed assignments and active employee identities are checked, but the interleaved ordering counterexample above is accepted. | **FAIL** |
| APPROVAL_006 | Domain transition matrix covers pending→approved/rejected and approved→revoked/consumed; terminal and unknown values deny. | PASS |
| APPROVAL_007 | Inclusive expiration, unchanged original expiry and monotonic observed clock are covered. Source also disallows rejecting/revoking expired records; the register only mandates approval and consumption denial. | PASS, qualification |
| APPROVAL_008 | One authority lock serializes duplicate creation and consumption; barrier tests assert one winner and exactly one authorized entry for concurrent consume, or zero/one according to revoke-versus-consume winner. They do not correlate the concurrent authorized entry's full fields; separate sequential audit tests do. | PASS, process-local qualification |
| APPROVAL_009 | Unknown, pending, mismatch, terminal and replay denials do not produce an extra authorized handoff in exercised cases. | PASS |
| APPROVAL_010 | Authority rechecks resource, organization, lifecycle and employee facts at approval and consumption; sequential mutated-snapshot cases restore eligibility and then succeed. Approval and lifecycle locks are separate, so check/use is not atomic against an independent concurrent lifecycle change; live replacement of immutable scope/directory is not exercised. | PASS for revalidation, atomicity qualification |
| APPROVAL_011 | Pending and transitions append audit before dictionary mutation; throwing-journal tests show failure leaves state unchanged and sequential records correlate approval/execution/repository. Audit does not contain action ID, revision or digest, and unknown IDs get a new invocation ID; process-local storage limits later reconstruction. | PASS for stated correlation, evidence qualification |
| APPROVAL_012 | Pre-cancellation prevents create, approve, reject, revoke and consume mutation; valid follow-up operations show retained state. | PASS |
| APPROVAL_013 | Actual development composition maps routes under local-operator policy; default approved scope is null, raw authority is not registered, and source agent options expose no approval functions. OpenAI/Ollama actual-host tests use synthetic/rejecting handlers; no approval-specific fabricated-principal test exists. | PASS, test qualification |
| APPROVAL_014 | Complete diff changes no existing financial or provider boundaries. Existing prompt-injection exact route assertion was changed, not deleted; all prior passing identity multiplicities are retained. The tests-only scope exception requires human confirmation. | QUALIFIED — scope exception |
| APPROVAL_015 | Retained isolated exact-SHA CTRF/TRX show 2,007 passed, zero failed/skipped; all 1,822 baseline instances and 185 added pass, with zero new warning identities and zero build errors. The test gap in APPROVAL_005 demonstrates this is not proof of correctness. | PASS for measured CI criteria |

## Limitations and required follow-up

- Approval dictionaries and the in-memory audit queue retain entries without eviction or bounds for the life of the process. Restart loses state; multiple processes do not coordinate. These are not durable, distributed or tamper-resistant evidence.
- The approval lock does not form a transaction with the lifecycle store's lock; authority can change after the snapshot is read. Current scope/directory registrations are immutable snapshots. A future real effect requires an independently designed atomic check/commit boundary, current policy source and appropriate audit/recovery semantics.
- Journal records include approval ID, organization, execution, repository, outcome, reason and policy version, but not action ID, candidate/base revision or evidence digest; unknown-ID denials use a new invocation ID. Correlation with the process-local approval record is not durable proof of the exact target.
- The supplied evidence digest is bound as a value, not verified against a real artifact, repository, or independent QA evidence. No provider, real resource, production credential or deployed host was exercised. Approval is not financial or deployment authority.
- Explicit exclusions remain production deployment; agent-controlled human approval; background-worker approval initiation; durable approval persistence; distributed approval coordination; real candidate artifact verification; independent validation of underlying QA evidence; real repository operations; provider activation; approval-based automatic resumption of existing executions; and new financial controls.
- The human implementation owner should correct the ordering check and add the interleaving regression without weakening existing tests. Human confirmation of the modified pre-existing route test's scope is also required. A fresh independent evaluation must inspect the corrected exact SHA and its successful isolated CI evidence, including baseline identity multiplicities and warnings.

**Final disposition: REJECT — TARGETED CORRECTION REQUIRED. Await explicit human approval.**
