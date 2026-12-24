# SEC-002 — Independent acceptance evaluation

- **Final disposition:** BLOCKED — PRECONDITIONS NOT MET
- **Evaluation date:** 2026-12-23
- **Repository / issue:** `kryptonian001/ai-organization-platform`, #75
- **Branch:** `feature/SEC-002`
- **Implementation SHA reviewed:** `dbd3f5c6ad4a65a86671df2a218ece2659ff0a3a`
- **Implementation parent:** `24619f1fb0b46e91f86555636ef45e3a177585f4`
- **Remote verification:** At evaluation start, local `HEAD`, `origin/feature/SEC-002`, and `git ls-remote` all resolved to the implementation SHA; the worktree was clean.

## Disposition and reason

The implementation is committed and pushed, and the exact-SHA full CI run and regression evidence succeeded. Source inspection also found a deny-by-default resource gateway, scoped authorization checks, revalidation, and audit-before-dispatch behavior. The final disposition is nevertheless **BLOCKED — PRECONDITIONS NOT MET** because the authorized implementation task's authoritative wording for RESOURCE_001–015 is not present in issue #75, its comments, or the checked-in repository. The issue has no comments; its body contains only generic acceptance criteria. The only numbered resource criterion found is the test name `RESOURCE_014_ActualProgramDeniesResourceReadWithoutApprovedScope`.

Without the approved criterion text, 14 criterion IDs cannot be traced to expected behavior and the remaining ID can only be assessed against its test-name description. I will not invent requirements or represent inferred coverage as verification of the authorized task. This is an evaluation-input blocker, not a finding that the implementation SHA is uncommitted or unpushed.

## Evidence and change-boundary verification

### Source inspection

The implementation diff from accepted main `9b5ef31fbafff9aef75cbe6c9f412045b18c7d51` contains 14 related production/test files: Program composition; the resource authorization, request, gateway, and terminal-contract types; the validated pilot-scope and immutable work-item scope propagation; lifecycle-store propagation; and focused scope, policy, gateway, and actual-Program tests. No dependency manifest, configuration, CI workflow, financial implementation, provider implementation, or unrelated documentation changed. `git diff --check origin/main...HEAD` passed. No implementation or test changes were made during this evaluation.

The GitHub issue body and comments and all tracked repository files were searched for the RESOURCE_001–015 register. No authoritative definitions were found. `RESOURCE_014` appears in the actual-Program test; other IDs do not appear in the repository.

### Executed evidence

| Evidence | Result |
|---|---|
| Accepted baseline, CI #209, SHA `9b5ef31fbafff9aef75cbe6c9f412045b18c7d51` | 1,563 passed; 0 failed; 0 skipped. The uploaded CTRF report was independently parsed. |
| Existing implementation push run, CI #211, exact implementation SHA | Successful complete-solution build, discovery, network-isolated baseline/current tests, regression comparison, and artifact publication. |
| Independent dispatch, CI #212, exact implementation SHA | Successful `workflow_dispatch`; all workflow steps succeeded. The workflow-selected comparison baseline was the implementation parent `24619f1fb0b46e91f86555636ef45e3a177585f4`. |
| CI #212 current CTRF report, independently parsed against CI #209 current CTRF report | 1,707 passed; 0 failed; 0 skipped; 0 lost passing baseline identities or multiplicities; 144 additional passing test executions. No non-passing status was present. |
| Resource-focused test executions within CI #212 full inventory | 144 passed; 0 non-passing. These include the new resource policy, gateway, scope, and application-composition cases. They ran as part of the full suite, not as a separately filtered isolated invocation. |
| CI #212 complete-solution builds | Baseline and current builds each succeeded with 0 errors and 34 warnings. The observed compiler/analyzer warning identities (`xUnit1051`, `xUnit2031`) were already present at CI #209; no new warning identity was found. |
| Network isolation | The workflow's test discovery and executions use `.github/scripts/isolated-dotnet.sh` (`sudo unshare --net`, loopback only, route check). Restore and builds occur outside that test namespace. |

CI evidence: [#209](https://github.com/kryptonian001/ai-organization-platform/actions/runs/51483538300), [#211](https://github.com/kryptonian001/ai-organization-platform/actions/runs/51490620575), and [#212](https://github.com/kryptonian001/ai-organization-platform/actions/runs/51494914648). The comparator checks passing test-name multiplicities; it does not prove assertion equivalence or production behavior. The focused resource cases passed in the full isolated inventory, but there was no standalone filtered isolated run: the approved workflow has no test-filter input, and this host had no usable Linux network-namespace runner.

## RESOURCE_001–015 acceptance coverage matrix

The authorized criterion statements were unavailable. Statuses below do not substitute inferred labels for the missing authorized text.

| Criterion | Status | Evidence / limitation |
|---|---|---|
| RESOURCE_001 | UNVERIFIED | No authoritative criterion wording found in issue #75, comments, or tracked files. |
| RESOURCE_002 | UNVERIFIED | No authoritative criterion wording found in issue #75, comments, or tracked files. |
| RESOURCE_003 | UNVERIFIED | No authoritative criterion wording found in issue #75, comments, or tracked files. |
| RESOURCE_004 | UNVERIFIED | No authoritative criterion wording found in issue #75, comments, or tracked files. |
| RESOURCE_005 | UNVERIFIED | No authoritative criterion wording found in issue #75, comments, or tracked files. |
| RESOURCE_006 | UNVERIFIED | No authoritative criterion wording found in issue #75, comments, or tracked files. |
| RESOURCE_007 | UNVERIFIED | No authoritative criterion wording found in issue #75, comments, or tracked files. |
| RESOURCE_008 | UNVERIFIED | No authoritative criterion wording found in issue #75, comments, or tracked files. |
| RESOURCE_009 | UNVERIFIED | No authoritative criterion wording found in issue #75, comments, or tracked files. |
| RESOURCE_010 | UNVERIFIED | No authoritative criterion wording found in issue #75, comments, or tracked files. |
| RESOURCE_011 | UNVERIFIED | No authoritative criterion wording found in issue #75, comments, or tracked files. |
| RESOURCE_012 | UNVERIFIED | No authoritative criterion wording found in issue #75, comments, or tracked files. |
| RESOURCE_013 | UNVERIFIED | No authoritative criterion wording found in issue #75, comments, or tracked files. |
| RESOURCE_014 | PARTIAL | Its test verifies that actual `Program` composition has no approved scope or `IResourceReadTerminal`, and the gateway denies the read without dispatch for OpenAI/Ollama and all four agent roles. The canonical authorized criterion text is still unavailable. |
| RESOURCE_015 | UNVERIFIED | No authoritative criterion wording found in issue #75, comments, or tracked files. |

The independent source and regression findings below provide substantive evidence, but they cannot be reassigned to criterion IDs without the authorized register.

## Architectural findings

### Resource authorization, scope, terminal, and gateway

**Source inspection:** `ResourceAuthorization` fails closed for undefined operations; missing/empty execution or assignment identities; an untrusted initiating principal; a non-running or wrong-purpose execution; a non-running/mismatched assignment; missing or mismatched resource scopes; an ineligible employee capability; non-allowlisted resource identifiers; and mismatched revisions. It binds the operation to the registered role and employee capability: SRE website diagnostics; Software Engineer repository/workspace reads; QA repository/workspace reads with the separate QA capability. The expected resource ID and pinned revision are compared exactly.

`PilotResourceScope` is an immutable record with validated canonical identifiers, separate engineering/QA workspace IDs, and a 40- or 64-character lowercase hexadecimal repository revision. `WorkItem.ResourceScope` is getter-only; work-item creation checks organization equality, and the in-memory lifecycle store copies the admitted seed scope into the work item. Tests exercise validation, organization binding, and scope preservation across plan and lifecycle transitions. This provides immutable admitted scope at the domain boundary; it is not filesystem or repository confinement.

The terminal is only an `IResourceReadTerminal` interface accepting the typed request and returning a string. No concrete resource terminal is registered. `Program` explicitly registers `ApprovedPilotResources(Scope: null)`, constructs keyed gateways without a terminal, and does not attach a resource function/tool to an agent. The actual-Program test asserts these registrations and observes denial with zero guarded provider requests and zero synthetic Ollama sends. An otherwise policy-authorized request without an adapter is also denied by the gateway.

The gateway records authorization before dispatch, re-captures context and re-evaluates policy immediately before terminal dispatch, rechecks after the read, and only returns the result after appending a completion record. Tests exercise denied requests with zero terminal calls, changed context before dispatch, invalidated execution/assignment after the read, cancellation, terminal failure, and audit append failures. A failed authorization-audit append prevents dispatch. A failed completion-audit append prevents result delivery. Audit records omit rejected request arguments.

**Authority qualification:** policy success requires both a non-null `ApprovedPilotResources.Scope` and an admitted work-item scope that exactly matches it and the organization. Thus work-item scope alone, prompt/objective text, assignment text, or a request-selected resource cannot grant access. However, `ApprovedPilotResources` is a publicly constructible value record and the implementation contains no approval identity, approval evidence, or trusted organizational approval workflow that establishes the provenance of a non-null value. Positive unit tests construct that value as a synthetic fixture. Actual `Program` composition supplies null, so no production resource grant is active and resource reads remain unavailable. The implementation therefore demonstrates the matching/deny behavior, not an operational trusted-approval process.

**Revalidation qualification:** policy and lifecycle state are checked before and after the read, but the check and terminal call are not held under one atomic lifecycle/resource lock. A state change in the interval between the pre-dispatch check and terminal use is not excluded by the current code. With no registered terminal, there is no current resource dispatch path; any later adapter activation needs a separately reviewed race and containment design.

### Identity, lifecycle, delegation, and audit alignment

The policy reuses `EmployeeCapabilityPolicy` over the trusted employee directory and requires the running assignment to bind the snapshot's employee ID and registered agent key. It checks the fixed trusted local-operator subject, delegated execution purpose, organization, execution lifecycle, and assignment lifecycle. It does not derive authority from prompt text, an objective, or a model-created plan. This is consistent with the accepted employee/capability boundary and execution/delegation lifecycle: authorization depends on admitted server-side execution and assignment state, not completion or assignment creation alone.

The gateway reuses the existing `IToolAuditJournal` and policy-versioned `ToolAuditEntry` path associated with SEC-TOOL-001; it adds no second audit/governance platform. The actual journal is an in-memory concurrent queue, not durable, cross-process, or tamper-resistant. An audit failure after a read can prevent delivery but cannot undo the read, and a failed journal cannot durably record its own failure.

### Alignment with architecture and financial/provider boundaries

- **ARCH-007:** organizational authorization remains application/domain-owned, separate from MAF orchestration. The implementation introduces no alternate agent framework or execution authority.
- **SEC-GOV-001:** the fixed capability/resource policy and action-boundary gateway are proportionate to a narrow pilot. There is no general policy language, approval service, human-approval engine, or claim that prompts or framework lifecycle provide security.
- **SEC-TOOL-001:** the existing audit journal is reused; no new actionable tool is exposed.
- **EXP-003:** both provider branches are represented in the actual-Program denial test. No resource terminal or provider request is activated by this work.
- **Accepted financial MVP:** the implementation diff does not modify financial limits, pricing, reservations, settlement, provider eligibility, configuration, or dependencies. The CI resource composition tests use guards/synthetic transports, and tests run in the workflow's no-external-network namespace. No live/billable provider call or real external resource access was made or authorized. Existing GPT-6 Luna / Standard and $0.00 external-expenditure restrictions remain unchanged.

No persistence, durable approval, retry/recovery system, independent QA executor, remediation runner, or release approval was added. Existing process-local storage remains process-local.

## Security findings and known limitations

1. **Current composition is fail-closed and not actionable:** `Program` has null approved scope and no terminal. Source and actual-host tests show the expected denial boundary; no real website, repository, Git, workspace, filesystem, or network adapter can be reached through this gateway as composed.
2. **Approval provenance is not implemented:** only a trusted composition can inject the `ApprovedPilotResources` value; no organizational approval evidence or actor binding is checked by this implementation. Do not populate the production registration until a separately authorized trusted source is specified and verified.
3. **Logical authorization is not physical isolation:** exact resource IDs and revision checks do not constrain DNS/network destinations, redirects, Git transport, filesystem paths, symlinks, process execution, or untrusted code. CI's network namespace applies to CI test execution only. This evaluation does not claim physical resource containment was implemented or tested.
4. **No production terminal or resource grant exists:** the terminal interface is a seam, not an adapter. No activation or live resource test was performed.
5. **Audit and lifecycle are process-local:** journal and lifecycle state are not durable or coordinated across instances. Revalidation is not an atomic check/use guarantee. A completion-audit failure withholds the result but cannot reverse a read already performed by a future adapter.
6. **Terminal result type is generic:** `Task<string>` does not itself enforce a resource-specific schema or prove that an implementation performs read-only behavior. No implementation is registered in the current host.

No current path from an exposed actionable agent tool to a real resource was identified in the inspected `Program` composition. This finding is limited to that composition and must not be read as a general in-process sandbox or physical isolation certification.

## Required targeted corrections and next gates

No source, test, configuration, dependency, or CI corrections were made. No production code correction is recommended for the currently deny-only composition within this review. To remove the evaluation blocker, provide the authorized RESOURCE_001–015 text and its authoritative source so every ID can be traced to evidence. If a separate filtered focused run is required, arrange an approved isolated runner that can execute that selection; it was not available locally and the checked-in workflow exposes only the full inventory.

Before any future resource activation, separately authorize and verify the approval-provenance source, terminal-specific argument/result constraints, stale-authority race behavior, audit-failure/uncertain-outcome operations, and physical network/Git/filesystem/process containment. These are activation gates, not changes made or authorized by this evaluation.

## Final recommendation

**BLOCKED — PRECONDITIONS NOT MET.** The implementation commit is pushed and regression evidence is successful, but the authoritative RESOURCE_001–015 acceptance register is absent. Until it is supplied and the unverified IDs are independently mapped and assessed, this evaluation cannot recommend acceptance of the authorized implementation task as a whole. This document does not authorize merge, issue closure, provider activation, resource grants, live external access, or any production deployment. Await explicit human approval.
