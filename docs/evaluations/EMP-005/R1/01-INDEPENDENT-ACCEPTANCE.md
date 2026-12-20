# EMP-005-R1 independent acceptance reevaluation

## Scope and recommendation

- Evaluated correction: `6cde9b99e76eb86d6f53949936e98253077d0444`, `feature/EMP-005`; parent and prior evaluation: `2e9fb58326529722d1598966a852fab1b7a85d4a`.
- Original accepted starting revision: `ada1dc27fc97dbce2f5a28de924af111c7a0e261` ([CI #117](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50569939492)); previously evaluated implementation: `a1d9ac2218aa3e4261769e320334189df353608b` ([independent CI #120](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50577482944)).
- [Issue #31](https://github.com/kryptonian001/ai-organization-platform/issues/31) remains open. This is evaluation only, not authorization to merge or close it.
- **Recommendation: do not accept or merge yet.** F1, F2 and F3-B are corrected, but F3-A remains: the SRE-inactive theory instance still executes with the CTO inactive instead. The extra xUnit1026 warning remains. Independent probes confirm the underlying policy denies an inactive SRE, but they do not restore the original persistent regression test.

## Disposition of previous findings

### F1 — Both checked-in manifests load: corrected

The correction adds explicit capabilities to `configuration/employees/employees.json`; the example manifest already has them. The real `JsonEmployeeDirectoryStore.Load` requires and validates the property and constructs the domain directory (`src/Organization.Infrastructure/Employees/JsonEmployeeDirectoryStore.cs:29-63`). Independent comparison of both manifests at the original starting revision and correction revision confirmed unchanged organization IDs, employee IDs, roles and active flags. In an independent local console probe compiled from the evaluated actual adapter and domain source, both absolute paths loaded successfully, with these original mappings:

| Manifest | Organization | CTO / SRE / SoftwareEngineer / QAEngineer |
|---|---|---|
| `employees.json` | `gaawcity` | `employee-001` / `employee-002` / `employee-003` / `employee-004` |
| `employees.example.json` | `example-organization` | `example-employee-001` / `example-employee-002` / `example-employee-003` / `example-employee-004` |

The new two-instance theory at `tests/AgentEvaluationTests/Employees/EmployeePersistenceAcceptanceTests.cs:709-769` also loads both real files through the adapter and asserts identities and configured sets; both instances passed in CI. This checks adapter behavior, not a fully configured production deployment.

### F2 — Empty recipient and independent controls: corrected at domain-policy boundary

`EmployeeReportingPolicy.IsDelegationEligible` now rejects an active recipient whose configured capability set is empty (`src/Organization.Domain/Employees/EmployeeReportingPolicy.cs:94-128`). The retained delegator check requires exact identity, active state and `ProposeAssignments`. The new synthetic-WebAPI-host test at `EmployeePersistenceAcceptanceTests.cs:649-706` asserts an eligible CTO, an active empty SRE, denial to that SRE, a positive QA direct-report control, and zero guarded sends. The preexisting restricted-CTO test now separately asserts denial to nonempty QA (`:465-548`).

An independent offline probe constructed valid four-role directories and exercised the actual domain policy with each factor isolated:

| Case | CTO active and configured to propose | SRE active and nonempty | Result |
|---|---|---|---|
| Positive control | Yes | Yes | eligible |
| Recipient restriction | Yes | Active, empty | denied |
| Delegator restriction | Active, no propose capability | Yes | denied |
| Inactive delegator | Inactive, configured | Yes | denied |
| Inactive recipient | Yes | Inactive, nonempty | denied |

The policy checks that the recipient has **some** capability, not a capability corresponding to a particular assignment: its API has no assignment capability parameter. Reporting relationships remain descriptive. This verifies the requested empty-recipient case, not task-specific authorization or runtime enforcement.

### F3-A — Inactive-role theory: not corrected

`tests/AgentEvaluationTests/Employees/EmployeeReportingPolicyTests.cs:209-247` still declares CTO and SRE theory rows but uses `e.Role != EmployeeRole.CTO`, ignoring `inactiveRole`. Both rows create an inactive CTO and active SRE. The original starting revision used `e.Role != inactiveRole`, so its SRE row had an active CTO and inactive SRE. The existing assertion and both names survive, but the original SRE-inactive behavior is not exercised by that theory. The independent probe above confirms the underlying policy denies that scenario; it is not a committed replacement test and cannot establish preservation of the original test behavior.

The independently dispatched R1 build reports `xUnit1026` at line 213 for unused `inactiveRole`. It has **35 warnings**, not the 34-warning original baseline. The warning has not been eliminated.

### F3-B — Duplicate-role fixture: corrected

The duplicate-role branch now copies the CTO role **and** its valid CTO capability list (`EmployeePersistenceAcceptanceTests.cs:158-163`). Both employee objects therefore pass constructor role-ceiling checks; their distinct IDs remain intact. The test additionally checks the directory-specific `exactly one employee` message (`:171-184`), rather than relying solely on an arbitrary `ArgumentException`. An independent real-adapter probe changed the second employee to CTO with a cloned CTO capability list and obtained `The directory must contain exactly one employee for each supported role.` from `EmployeeDirectory`; no out-of-role exception occurred.

## Twelve-requirement acceptance matrix

| # | Requirement | Result | Evidence / qualification |
|---|---|---|---|
| 1 | Reuse existing JSON persistence and registration | **Pass** | Existing adapter and `IEmployeeDirectoryStore` registration remain (`Program.cs:36-52`); both tracked manifests load (F1). |
| 2 | Preserve stable organization and employee identifiers | **Pass** | Baseline-to-R1 comparison and adapter probe verify all organization, role and employee identities (F1); startup retains trusted mapping validation. |
| 3 | Explicit, immutable allowlists | **Pass** | Required constructor input is copied and frozen (`Employee.cs:7-50`); existing defensive-copy test remains. |
| 4 | Missing configuration fails closed | **Pass** | Adapter requires the field and named array; actual WebAPI startup eagerly resolves the directory. Synthetic startup tests cover missing, null and non-array. |
| 5 | Empty capability lists grant no eligibility | **Pass for domain eligibility** | All per-capability queries deny an empty list; an empty recipient and an empty delegator cannot participate in delegation (F2). |
| 6 | Reject unknown, noncanonical and duplicate capabilities | **Pass** | Exact enum name checks in JSON adapter and duplicate check in `Employee`; startup tests cover unknown, case, numeric and duplicate. |
| 7 | Cannot exceed the role ceiling | **Pass** | Constructor validates configured capabilities against the role ceiling, including undefined values; cross-role startup test remains. |
| 8 | Eligibility intersects configuration, role ceiling, trusted identity and active state | **Pass at domain-policy boundary** | `EmployeeCapabilityPolicy.cs:9-47` checks exact identity values, active state, configured capability and ceiling; WebAPI binds its directory to the trusted budget mapping. Policy callers must supply trusted context; this is not authentication by itself. |
| 9 | Reporting and delegation honor configured restrictions | **Pass for specified domain eligibility; limitation** | CTO must have `ProposeAssignments`, recipient must be active and have a nonempty configured set, and direct-report identity must match (F2). No assignment-specific recipient capability is evaluated. |
| 10 | Actual WebAPI rejects invalid capability configuration with zero additional synthetic sends | **Pass for tested cases** | Eight theory instances use `WebApplicationFactory<Program>`, restore the production JSON registration, trigger startup via `host.Services`, assert rejection and zero guarded sends (`EmployeePersistenceAcceptanceTests.cs:405-460, 551-646`). Other financial and network dependencies are synthetic. |
| 11 | Financial, provider and runtime delegation safeguards not weakened or bypassed | **Pass within inspected diff** | Neither EMP-005 nor R1 changes financial, provider, transport or existing advisory runtime delegation implementation. Keyed identity/active checks and existing financial controls remain; no live provider call was made. This is not a claim that domain policy gates all runtime activity. |
| 12 | Migrate fixtures without removing or weakening original acceptance assertions | **Fail** | The duplicate-role behavior is restored (F3-B), but the SRE-inactive parameterized scenario still exercises the wrong state (F3-A). Names and counts alone do not establish original behavior. |

## Independently initiated CI and regression comparison

After verifying the remote branch pointed to the correction SHA, the evaluator ran `gh workflow run ci.yml --repo kryptonian001/ai-organization-platform --ref feature/EMP-005`. [Independent CI #123, attempt 1](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50579252848) was a `workflow_dispatch` by `kryptonian001`, ran the exact correction SHA, and completed successfully on 2026-12-20 UTC. The existing workflow and isolation script were unchanged by R1. Setup and package restore use normal networking; discovery and both test runs execute in a fresh network namespace with only loopback and a fail-closed route check. No live or billable provider calls were made; authorized external API expenditure was $0.00.

| CI measurement | Workflow-selected baseline `2e9fb58326529722d1598966a852fab1b7a85d4a` | R1 `6cde9b99e76eb86d6f53949936e98253077d0444` |
|---|---:|---:|
| Test instances passed | 1,382 | 1,385 |
| Failed / skipped | 0 / 0 | 0 / 0 |
| Build errors | 0 | 0 |
| Build warnings | 35 | 35 |

The three added executions are the empty-recipient host test and the two checked-in-manifest theory rows. Comparator self-tests, discovery, both isolated executions, comparison and artifact upload succeeded. The selected baseline is the prior documentation commit, not the original accepted baseline; it contains the same implementation tests as #120. The run artifact is `ci-evidence-50579252848-1`, ID `17346732280`, SHA-256 `620aa7227d7efa06c3a14027a5b86f0c4793a2b35a3867c9160be0a6762c0d20`, with reported expiry 2027-01-19.

The evaluator separately downloaded current CTRF results from the original CI #117 and independent implementation CI #120 and compared each to #123's current CTRF report using the repository comparator:

```text
Accepted CI #117 vs R1:
Baseline: 1371 tests, 1371 passed
Current: 1385 tests, 1385 passed
No previously passing tests regressed or disappeared.

Implementation CI #120 vs R1:
Baseline: 1382 tests, 1382 passed
Current: 1385 tests, 1385 passed
No previously passing tests regressed or disappeared.
```

The comparator counts passing-name occurrences as a multiset, preserving multiplicity even for repeated names. Both original inactive-role instances remain present and pass, but F3-A proves the important distinction: the SRE-named instance no longer executes the original SRE-inactive fixture. This comparison therefore verifies retained passing identities and multiplicities, **not** preservation of all original test behavior.

## Architecture and remaining limitations

- The JSON adapter remains behind the existing application interface, with immutable domain configuration and the existing role ceiling. The correction changes only the checked-in manifest, domain reporting policy, and persistence acceptance tests. It adds no database, dynamic provisioning, generic RBAC, financial authority, provider activation or runtime permission grant.
- The domain eligibility methods rely on caller-supplied identity values. The existing advisory runtime `DelegationService` does not call these domain policies, and its assignment restrictions, financial/provider authorization and keyed-client safeguards remain separate and unchanged. Do not treat this evaluation as proof of runtime enforcement of configured capabilities. Static informational `OrganizationTools` is not trusted authorization.
- The host integration tests intentionally replace financial and transport services with synthetic implementations. No live provider behavior or production activation was verified. The independent console probe compiled source in session storage with a local-only package source; it made no external API calls and did not modify repository source or configuration.
- CI artifacts have limited retention. Scope is the correction, original acceptance requirements and directly related composition, not an exhaustive audit. F3-A and the extra warning remain open; the positive independent probe is evidence of current behavior, not a durable automated regression test.

## Final acceptance recommendation

**Do not accept or merge at this revision.** Request separately authorized correction of F3-A and rerun verification, including the warning count and both original theory scenarios. Await human approval; do not close issue #31.
