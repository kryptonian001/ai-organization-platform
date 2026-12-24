# SEC-006 — Independent Acceptance Evaluation

## Disposition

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
