# SEC-006 — R1 Independent Acceptance Evaluation

## Disposition

**ACCEPT WITH QUALIFICATIONS for the specified development-only, process-local scope**, subject to human approval. The previous ordering rejection is resolved by the user's explicit requirement clarification, not by a production-code change. Exact-target CI and the retained results support the stated regression criterion. No other material defect was demonstrated within this narrow scope.

This evaluation does **not** authorize a merge, issue closure, production deployment, provider activation, real repository operation, or real release. In particular, revalidation uses immutable in-process authority snapshots; it is not live revocation. If the owner intends APPROVAL_010 to require immediate reflection of external directory or policy changes, acceptance of that stronger requirement is **not established** and needs a separate design or explicit scope decision.

## Revision and review scope

- Evaluated target: `c9780182def3f4e35e810fec3e4f47ccf8a13349`; parent: `d9197eecfb2deacfe6a9dd92151e1c0074b4346c`; accepted baseline: `9e5c22587eb57d951e9d74a2d8c58cca18435f8b`.
- The complete committed baseline-to-target source and test diff was inspected. The parent-to-target diff changes the criteria, adds one positive authority test and its fixture variant, and records the authorized endpoint-inventory correction. It does **not** change production code or remove the negative ordering tests.
- The prior report was read from commit `1821e4e2fd7a9436be2cfd89d7996f62d5cca1e7`, not from the working tree. It rejected parent `d9197ee` because an intermediate QA assignment could precede final engineering when another QA followed. The target's own committed `01-INDEPENDENT-ACCEPTANCE.md` is an earlier blocked precondition report; neither it nor the prior report is rewritten here.
- The user explicitly clarified that intermediate QA is permitted if final QA follows final engineering, and explicitly authorized the SEC-004 endpoint inventory correction. These are review inputs; they do not themselves authorize deployment or merge.
- The existing working tree had modifications to the criteria, earlier report and authority tests. Findings are based on committed Git objects, not those modifications. This new report is the only file authored in this reevaluation. No tests were run, and no source, other report, commit or push was changed.

## Ordering, guard trace and regression

`HumanApprovalAuthority.GetAuthorityDenialReason` first checks approved scope, a completed operator-originated delegation, organization and exact resource scope, a recorded plan, and completion of **all** assignments. It then requires both engineering and QA, checks every relevant employee identity against active directory entries, and denies when `max(QA.Sequence) <= max(SoftwareEngineer.Sequence)` (`src/Organization.Application/Services/Security/HumanApprovalAuthority.cs:268–369`). `WorkItem.RecordPlan` requires consecutive sequence numbers, and `StartAssignment` requires earlier assignments completed (`src/Organization.Domain/WorkItems/WorkItem.cs:84–159`).

Thus engineer(1), QA(2), engineer(3), QA(4) is accepted because final QA follows final engineering. This was the prior report's counterexample, but it is allowed under the clarified requirement. The prior conclusion was based on a stricter interpretation; it is superseded on that point, not corrected by an implementation change.

The target's `IntermediateQaIsPermittedWhenFinalQaFollowsFinalEngineering` constructs exactly that complete sequence, asserts pending, approved and consumed states, checks one correlated authorized handoff, and denies replay (`tests/AgentEvaluationTests/Security/HumanApprovalAuthorityTests.cs:111–132, 435–464`). Both retained negative variants — QA(1), engineer(2), and engineer(1), QA(2), engineer(3) — are otherwise eligible and fail specifically at the role-ordering guard (`HumanApprovalAuthorityTests.cs:75–109, 435–464`). CI #238 current CTRF **and** TRX show the positive and both negative cases passed; its parent baseline retains and passes both negative cases. These tests establish the tested sequences, not all imaginable lifecycle or policy changes.

## Committed change inventory

| Path | Baseline-to-target change |
|---|---|
| `docs/evaluations/SEC-006/00-ACCEPTANCE-CRITERIA.md` | Adds criteria and exclusions, with clarified ordering and route-test authorization. |
| `docs/evaluations/SEC-006/01-INDEPENDENT-ACCEPTANCE.md` | Adds the earlier blocked precondition assessment. |
| `src/Agents.WebAPI/Extensions/DevelopmentEndpointExtension.cs` | Constructs the authority and maps development approval routes. |
| `src/Agents.WebAPI/Extensions/HumanApprovalEndpointExtension.cs` | Adds authenticated create, approve, reject, revoke and handoff routes. |
| `src/Organization.Application/Services/Security/HumanApprovalAuthority.cs` | Adds process-local policy checks, transitions and auditing. |
| `src/Organization.Domain/Security/HumanApproval.cs` | Adds target validation, records, expiry and transition rules. |
| `tests/AgentEvaluationTests/Security/HumanApprovalDomainTests.cs` | Adds domain validation and transition tests. |
| `tests/AgentEvaluationTests/Security/HumanApprovalAuthorityTests.cs` | Adds authority, ordering, replay, audit, cancellation and concurrency tests. |
| `tests/AgentEvaluationTests/Security/HumanApprovalApplicationTests.cs` | Adds synthetic actual-host composition tests. |
| `tests/AgentEvaluationTests/Security/PromptInjectionApplicationTests.cs` | Updates the exact allowed POST inventory to include the new routes; expressly authorized by the user. |

## CI and independent evidence comparison

GitHub run metadata identifies [CI #238, run 51673264479](https://github.com/kryptonian001/ai-organization-platform/actions/runs/51673264479) as completed successfully for exact target `c9780182def3f4e35e810fec3e4f47ccf8a13349`. GitHub reports retained artifact `ci-evidence-51673264479-1`, ID `17802943893`, archive digest `sha256:6e53bf4f39ce2484765f28a99bf96087000fe2fb5c1a3ce3d66ca679a3c31245`. The supplied extracted files and logs were inspected locally; the downloaded archive itself was not independently rehashed against that digest.

The source workflow invokes `.github/scripts/isolated-dotnet.sh` for discovery and test execution; that script uses a fresh network namespace, enables loopback, and fails if IPv4 or IPv6 routes exist. Restore and build are outside that namespace. This evidence does not establish physical isolation or deployed-host behavior. The user-supplied log confirms checkout at target and the workflow commands; no local test or provider request was performed for this review.

| Retained evidence | Selected commit / role | Discovery rows | CTRF passed / total | TRX passed / executed | Failed / skipped or not executed |
|---|---|---:|---:|---:|---:|
| #233 current | Accepted baseline `9e5c225` | 1,814 | 1,822 / 1,822 | 1,822 / 1,822 | 0 / 0 |
| #236 baseline | Accepted baseline `9e5c225` | 1,814 | 1,822 / 1,822 | 1,822 / 1,822 | 0 / 0 |
| #236 current | Parent `d9197ee` | 1,999 | 2,007 / 2,007 | 2,007 / 2,007 | 0 / 0 |
| #238 baseline | Parent `d9197ee` | 1,999 | 2,007 / 2,007 | 2,007 / 2,007 | 0 / 0 |
| #238 current | Target `c978018` | 2,000 | 2,008 / 2,008 | 2,008 / 2,008 | 0 / 0 |

Discovery rows differ from executed instances because theories can expand during execution. CTRF also reports zero pending and other results; TRX reports zero errors, timeouts, aborted, inconclusive, not runnable and pending results. TRX result element counts agree with the counters.

**Baseline selection matters:** #238's `baseline/commit.txt` selects the parent, not the accepted baseline. Its retained `regression.txt` reports 2,007 baseline and 2,008 current passes with no previously passing tests regressed or disappeared. Independently comparing the multisets of CTRF **passed test names**, including multiplicities:

- #233 current versus #238 current: **zero lost instances**, 186 added instances (83 domain, 72 authority, 31 application).
- #236 accepted-baseline run versus #238 current: zero lost instances, 186 added.
- #236 current versus #238 parent baseline: identical passing-name multisets, 2,007 each.
- #238 parent baseline versus target: zero lost instances, exactly one added instance, `AgentEvaluationTests.Security.HumanApprovalAuthorityTests.IntermediateQaIsPermittedWhenFinalQaFollowsFinalEngineering`.

A name/multiplicity comparison cannot prove identical assertions. The one pre-existing changed test is the expressly authorized exact route-inventory correction. Both target builds and baseline builds in the supplied #238 complete-solution log report success, **34 warnings and zero errors**. Independently normalized warning identities by repository-relative source path, line, column, diagnostic code and message (removing checkout root and project suffix) yield 34 distinct identities in #233 current, #238 current and #238 parent baseline; **zero added and zero removed** against #233 current. Each build emitted 68 matching warning log lines because diagnostics also appear in the summary; no warning lines were unmatched by the normalization.

For reproducibility, SHA-256 of inspected extracted #238 current `results.json` is `afef6e6769c845ea30460961b89465cd2dd779b077f27739184bc2815c3e4103`; `results.trx` is `ea953b9157e4ad0d08c9282af292f1bce84c782f25ea27fc6fbd137fd0e06736`; `regression.txt` is `6e98f1f35828f0601200735c137f5d08d9083e65f041295244a4ec6f2bb82cc9`. The supplied #238 full log hash is `07c0361603f1a3ba0ddd5205ee6e73b4441bf3e1ce35910b8d463e8d4554cb0b` and #233 full log hash is `fbd9332ff3407080d60d39ca708aae7ccd9a846aa0765ff32de3235e12e079e5`. These hashes identify inspected files, not independently verified provenance of their extracted contents.

## Acceptance matrix

PASS means the committed source and inspected exact-target results support the **narrow stated criterion**, subject to the limitations below; it does not imply operational authorization.

| ID | Result | Evidence and qualification |
|---|---|---|
| APPROVAL_001 | PASS | Pending record, server-generated approval/action GUIDs, fixed expiry and immutable target: `HumanApprovalAuthority.cs:34–98`; `HumanApproval.cs:12–19, 67–78`. Tests inspect identifiers and pending audit: `HumanApprovalAuthorityTests.cs:20–44`. |
| APPROVAL_002 | PASS, credential qualification | Five routes require the operator policy and explicitly authenticate its scheme: `HumanApprovalEndpointExtension.cs:15–89, 110–138`; authority requires the exact subject: `HumanApprovalAuthority.cs:226–241`. HTTPS and credential validation: `LocalOperatorAuthenticationHandler.cs:30–95`. Missing and invalid credentials are tested across both host configurations: `HumanApprovalApplicationTests.cs:31–58`. A bearer credential does not independently prove a human is operating it; no approval-specific fabricated-`HttpContext.User` test was identified. |
| APPROVAL_003 | PASS | Only exact `ReleaseHandoff` is valid (`HumanApproval.cs:21–35`); consume records authorization rather than performing deployment (`HumanApprovalAuthority.cs:192–220`). Invalid action tests: `HumanApprovalDomainTests.cs:11–77`. |
| APPROVAL_004 | PASS | Target record equality includes action, organization, execution, repository, base, candidate and digest before mutation (`HumanApprovalAuthority.cs:121–137`). Each field and null is varied at approval and consumption, followed by valid transitions (`HumanApprovalAuthorityTests.cs:134–165`). Supplied candidate and digest values are not artifact verification. |
| APPROVAL_005 | PASS under clarification | Eligibility, completion, resource scope, identities and final QA after final engineering are checked (`HumanApprovalAuthority.cs:268–369`). The new positive interleaving and retained negative cases passed in #238, as detailed above. |
| APPROVAL_006 | PASS | Only pending→approved/rejected and approved→revoked/consumed are allowed (`HumanApproval.cs:80–97`); matrix and replay tests: `HumanApprovalDomainTests.cs:90–108`; `HumanApprovalAuthorityTests.cs:167–180`. |
| APPROVAL_007 | PASS, clock qualification | Inclusive expiry, no extension and monotonic observed time: `HumanApproval.cs:99–103`; `HumanApprovalAuthority.cs:149–155, 175–190, 372–382`; tests: `HumanApprovalAuthorityTests.cs:183–202`. Reject and revoke also fail after expiry. An unobserved clock excursion cannot be detected. |
| APPROVAL_008 | PASS, process-local | A single authority lock serializes duplicate creation and consume/revoke (`HumanApprovalAuthority.cs:26–29, 41–98, 111–223`). Barrier tests assert one winner and appropriate authorized-entry count (`HumanApprovalAuthorityTests.cs:360–391`). No cross-process or restart coordination. Exact targets cannot be recreated even after expiry, rejection or revocation. |
| APPROVAL_009 | PASS | Binding, expiry, state and authority checks precede authorization (`HumanApprovalAuthority.cs:121–173, 192–220`). Unknown, mismatched, pending, terminal and replay cases: `HumanApprovalAuthorityTests.cs:134–180, 281–295`; `HumanApprovalApplicationTests.cs:84–109, 141–162`. |
| APPROVAL_010 | QUALIFIED PASS for captured authority only | Resource, organization, lifecycle and employee facts are checked at create, approval and consume (`HumanApprovalAuthority.cs:59–62, 165–173, 268–369`); changed-snapshot tests cover approval and consumption (`HumanApprovalAuthorityTests.cs:204–249`). The actual singleton directory and resource scope are immutable captured snapshots, not live-refreshing sources (`EmployeeDirectory.cs:5–8, 41–67`; `Program.cs:95–111, 234–235`). Separate locks do not provide a general atomic transaction with an arbitrary lifecycle store. The actual in-memory store snapshots under lock and prohibits assignment mutation after completion (`InMemoryExecutionLifecycleStore.cs:206–220, 260–289`); no reachable completed-work race in that implementation was demonstrated. |
| APPROVAL_011 | PASS, audit qualification | Success audit precedes dictionary mutation (`HumanApprovalAuthority.cs:86–96, 210–220, 384–432`); throwing-journal cases cover creation, transitions and denial (`HumanApprovalAuthorityTests.cs:313–358`). Entries correlate approval ID, execution and repository, but not action ID, revisions or digest; unknown-ID denials use a new invocation ID. Audit is in-memory and not durable or tamper-resistant. A journal that appends and then throws could leave an entry without corresponding mutation; the test journal throws before append. |
| APPROVAL_012 | PASS | Pre-cancellation checks precede operation and mutation (`HumanApprovalAuthority.cs:39–43, 86–92, 109–113, 210–218`); create and all transitions are covered (`HumanApprovalAuthorityTests.cs:281–311`). This is not a guarantee of atomic cancellation at every later instant. |
| APPROVAL_013 | PASS, synthetic-host qualification | The authority is locally constructed rather than registered raw; development-only routes and default null resource scope: `DevelopmentEndpointExtension.cs:26–40`; `Program.cs:234–235, 438–442`. Actual-host tests cover both provider configurations, default denial, non-registration and production absence (`HumanApprovalApplicationTests.cs:60–79, 118–187`). Restricted agent-tool inventory remains asserted (`PromptInjectionApplicationTests.cs:185–206`). Hosts use synthetic handlers rather than real providers. |
| APPROVAL_014 | PASS within reviewed diff | No existing financial, credential, provider, resource or lifecycle implementation was changed. The exact POST inventory was expanded, not removed (`PromptInjectionApplicationTests.cs:209–231`), with explicit user authorization. Retained CI and independent multiset comparison support regression preservation, subject to assertion-equivalence limitations. |
| APPROVAL_015 | PASS for measured CI criteria | Exact-target #238 shows 2,008 passed, no failed or skipped; independent name-multiset comparison retains all 1,822 accepted-baseline instances and adds 186. Complete builds show zero errors and no new normalized warning identities. See CI section for baseline selection and evidence boundaries. |

## Limitations and required future boundaries

- Approval dictionaries and the in-memory audit queue are unbounded and process-local; restart loses state and multiple processes do not coordinate. Audit-before-mutation is not durable, transactional or tamper-resistant proof.
- Captured directory and resource snapshots do not reflect external changes while the process remains alive. A future real effect requires an independently designed live authority source and atomic check/commit, audit and recovery boundary. The separate lifecycle lock is not a general transaction, even though the present terminal in-memory work record cannot be modified through normal assignment operations.
- The digest and candidate are exact bound values, not verified evidence of a real artifact, repository or independent QA result. There is no approval-based automatic execution resumption.
- Explicit exclusions remain production deployment; agent-controlled human approval; background-worker approval initiation; durable approval persistence; distributed approval coordination; real candidate artifact verification; independent validation of underlying QA evidence; real repository operations; provider activation; approval-based automatic resumption of existing executions; and new financial controls.
- The default composition denies approval without an approved resource scope. Synthetic host tests and network-isolated CI do not establish production readiness or real-provider behavior.

**Final disposition: ACCEPT WITH QUALIFICATIONS for the reviewed scope; await human approval.**
