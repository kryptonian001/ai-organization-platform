# EMP-005 independent architectural and implementation acceptance

## Scope and disposition

- Evaluated implementation: `a1d9ac2218aa3e4261769e320334189df353608b`, branch `feature/EMP-005`.
- Accepted starting revision: `ada1dc27fc97dbce2f5a28de924af111c7a0e261` ([CI #117](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50569939492)). The implementation commit is its direct child.
- Issue: [#31](https://github.com/kryptonian001/ai-organization-platform/issues/31). Evaluation only; no implementation, test, dependency, configuration, or CI modifications were made.
- **Recommendation: do not accept or merge this implementation as EMP-005 complete.** The checked-in manifest is not migrated, an empty-capability recipient remains delegation-eligible, and existing fixture migrations weaken two original behavioral checks. The independent CI is green but does not detect these defects. Human review and separately authorized follow-up are required; do not close the issue.

## Findings

### F1 — Checked-in manifest is rejected (acceptance blocker)

`configuration/employees/employees.json` is tracked and unchanged from the starting revision. All four employee objects omit `Capabilities`. `JsonEmployeeDirectoryStore.Load` requires that property for every object (`src/Organization.Infrastructure/Employees/JsonEmployeeDirectoryStore.cs:29-63`), and actual WebAPI startup eagerly resolves the directory (`src/Agents.WebAPI/Program.cs:278-281`). Consequently, supplying that checked-in manifest as `Organization:EmployeeManifestPath` fails startup with `InvalidDataException`. The migrated `employees.example.json` does load and retains the original example IDs; it does not migrate the other tracked manifest. No assumption is made that the checked-in manifest is selected by default: its configured path is owner supplied.

A local, non-networked probe compiled the evaluated domain, real `IEmployeeDirectoryStore`, and real JSON adapter directly from this revision in a session-only .NET 11 console project. Calling `Load()` with each absolute path produced:

```text
Checked-in manifest rejected: Missing, duplicate or unexpected employee manifest properties
Example manifest loaded: 4 employees
```

This confirms the actual adapter behavior, not a surrogate parser. The WebAPI startup consequence follows from its eager resolution; the existing synthetic-host startup tests do not exercise the checked-in manifest.

### F2 — Empty recipient can be delegation-eligible (acceptance blocker)

`EmployeeReportingPolicy.IsDelegationEligible` checks the delegator's `ProposeAssignments` eligibility but checks the recipient only for exact ID/key, active state, and reporting relationship (`src/Organization.Domain/Employees/EmployeeReportingPolicy.cs:94-128`). It never consults the recipient's configured capabilities. A CTO with `ProposeAssignments` and an active direct-report SRE with an empty set therefore returns **true**, although the SRE is ineligible for every capability. This contradicts the requested no-eligibility and configured-restriction guarantees for delegation. The new host test removes the CTO's `ProposeAssignments` at the same time as emptying the SRE set, so its negative assertion cannot isolate the recipient restriction (`tests/AgentEvaluationTests/Employees/EmployeePersistenceAcceptanceTests.cs:447-519`).

Independent local domain probe, using the evaluated domain source, a valid four-role directory, CTO capabilities `[ProposeAssignments]`, and empty SRE capabilities:

```text
SRE any capability eligible: False
CTO -> empty-capability SRE delegation eligible: True
```

This finding concerns the domain eligibility result, not a claim that a real provider request was sent. The existing runtime delegation service is advisory and does not call either employee policy; this limitation predates the implementation and must not be interpreted as runtime enforcement or as a new provider grant.

### F3 — Migrated tests retain identities but lose behavioral coverage (acceptance blocker)

- In `tests/AgentEvaluationTests/Employees/EmployeeReportingPolicyTests.cs:209-247`, the `inactiveRole` theory parameter is ignored: both the CTO and SRE cases deactivate the CTO. The assertion remains, but the original SRE-inactive/CTO-active recipient-denial case is no longer exercised. The new build warning `xUnit1026` independently flags the unused parameter. The starting revision used `e.Role != inactiveRole`.
- In `tests/AgentEvaluationTests/Employees/EmployeePersistenceAcceptanceTests.cs:140-173`, the duplicate-role case changes an SRE's role to CTO but leaves its SRE-only capabilities intact. The new `Employee` constructor rejects an out-of-role capability before `EmployeeDirectory` can reject duplicate roles; the broad `Assert.Throws<ArgumentException>` still passes. Thus this instance no longer proves the original duplicate-role directory invariant through the JSON adapter. The directory's invariant itself remains present (`src/Organization.Domain/Employees/EmployeeDirectory.cs:19-30`).

These are behavioral regressions in test fixtures, not missing test names. A passing identity/multiplicity comparator cannot detect them.

## Acceptance matrix

| # | Authorized requirement | Result | Evidence and qualification |
|---|---|---|---|
| 1 | Reuse existing JSON persistence and registration | **Partial** | Existing adapter and singleton registration are reused (`Program.cs:36-52`); actual committed manifest is incompatible (F1). |
| 2 | Preserve stable organization and employee identifiers | **Partial** | IDs, roles and keys in both tracked manifests are unchanged; directory and budget identity binding remain ordinal and exact. The checked-in manifest cannot load until migrated (F1). |
| 3 | Explicit, immutable capability allowlists | **Pass** | Mandatory constructor input is copied and frozen (`Employee.cs:7-48`); snapshot test mutates the input array. |
| 4 | Missing configuration fails closed | **Pass** | Required property and array checks reject absent, null and non-array data; WebAPI resolves the directory during startup. The operational consequence for the unmigrated manifest is F1. |
| 5 | Empty lists grant no eligibility | **Fail** | `EmployeeCapabilityPolicy.IsEligible` denies every capability, but delegation eligibility can still return true for an empty recipient (F2). |
| 6 | Reject unknown, noncanonical and duplicate capabilities | **Pass** | JSON requires exact canonical enum names; the domain rejects duplicates. Invalid startup theory covers unknown, case, numeric and duplicate scenarios. |
| 7 | Configuration cannot exceed role ceiling | **Pass** | Constructor validates every configured capability against the unchanged role ceiling, including undefined enum values (`Employee.cs:31-41`, `EmployeeCapabilityPolicy.cs:49-94`). Cross-role startup test rejects it. |
| 8 | Eligibility intersects configuration, role, trusted identity and active state | **Pass, domain policy only** | `EmployeeCapabilityPolicy.IsEligible` checks exact organization, employee and key, active state, configured set and role ceiling (`EmployeeCapabilityPolicy.cs:9-46`); WebAPI validates the directory against the trusted budget mapping at startup. The policy itself accepts supplied identity strings and does not authenticate callers; it is not wired as a runtime authorization gate. |
| 9 | Reporting and delegation honor configured restrictions | **Fail** | The delegator's assignment capability is checked, but recipient capabilities are not (F2). Reporting relationships are descriptive, not capability grants. |
| 10 | Actual WebAPI rejects invalid capability configuration with zero additional synthetic sends | **Pass, tested cases** | Production WebAPI registration and JSON store are restored in `WebApplicationFactory`; eight invalid cases force `host.Services` startup and assert zero guarded sends (`EmployeePersistenceAcceptanceTests.cs:385-443, 525-618`). Other financial and network services are deliberately synthetic; this is not live-provider verification. |
| 11 | Financial, provider and runtime delegation safeguards not weakened or bypassed | **Pass for unchanged implementation surface; limitation** | The implementation diff does not modify financial/provider/transport/runtime delegation code or dependency/CI configuration. Keyed client identity and active-state checks and advisory plan validation remain. This is not a claim that the new domain capability policy is enforced on existing advisory runtime paths; see limitations. |
| 12 | Migrate fixtures without removing or weakening original acceptance assertions | **Fail** | Test identities and literal assertions remain, but the inactive-recipient and duplicate-role scenarios are weakened (F3). CI adds an analyzer warning. |

## Independently initiated CI evidence

On 2026-12-20 UTC the evaluator dispatched the existing `ci.yml` workflow via `gh workflow run ci.yml --repo kryptonian001/ai-organization-platform --ref feature/EMP-005` after verifying that the remote branch pointed to the evaluated SHA. The resulting [independent CI #120, attempt 1](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50577482944) is a `workflow_dispatch` by `kryptonian001`, head SHA `a1d9ac2218aa3e4261769e320334189df353608b`, and completed successfully. Its selected baseline was exactly `ada1dc27fc97dbce2f5a28de924af111c7a0e261`.

| Measurement | Baseline in #120 | Evaluated revision in #120 |
|---|---:|---:|
| Passing test instances | 1,371 | 1,382 |
| Failed / skipped instances | 0 / 0 | 0 / 0 |
| Build errors | 0 | 0 |
| Build warnings | 34 | 35 |

The extra warning is `xUnit1026` on the ignored `inactiveRole` parameter (F3). The 11 additional passing instances are eight invalid-configuration theory cases, one restricted-eligibility case, and two capability constructor/snapshot cases. The workflow's comparator self-tests, test discovery, both executions, comparison and artifact upload all succeeded. The [run artifact](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50577482944) is `ci-evidence-50577482944-1`, artifact ID `17346226574`, SHA-256 `45df76729806fc126f6c4d62c18f2c37b137b895c40d0c764f5f75649f2f743f`, scheduled to expire 2027-01-19.

CI restores packages and downloads actions outside isolation, but discovery and both test executions run under `.github/scripts/isolated-dotnet.sh`: a fresh network namespace, loopback only, with a fail-closed route check. The local probes used only local source and SDK with a local-only restore source. No provider API was invoked by this evaluation; authorized external API expenditure was $0.00. This does not claim that all CI setup networking is disabled.

## Regression comparator evidence

The accepted [CI #117](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50569939492) artifact's **current** CTRF report was downloaded separately and compared directly with #120's **current** CTRF report using the evaluated repository's `.github/scripts/compare_test_results.py`. Output:

```text
Baseline: 1371 tests, 1371 passed
Current: 1382 tests, 1382 passed
No previously passing tests regressed or disappeared.
```

The workflow also independently compared its rerun of the accepted baseline against its current run, with the same totals and result. The comparator counts `(name, status)` occurrences and subtracts passing-name multisets, so repeated names and parameterized instance multiplicity are retained rather than collapsed into a set. Both inactive-role theory instances appear in the reports, but F3 demonstrates why retaining identities and counts is not proof that their original scenarios or assertions still exercise the same behavior. The comparator does not establish semantic equivalence, exact parameter identity where a reporter emits identical names, or absence of weakened assertions.

## Architecture alignment and limitations

- JSON remains behind `IEmployeeDirectoryStore`; domain owns immutable employee data, capability ceiling and reporting policies; startup binds the loaded directory to trusted financial identities. No new database, dynamic provisioning, generic RBAC, financial authority, provider activation, or runtime permission grant was added in the implementation diff.
- The checked-in manifest and the example have different migration status (F1). Startup requires an explicitly configured absolute path and other valid financial/provider settings; the invalid-configuration host tests use synthetic dependencies to reach this path without external sends.
- Capability and reporting policies are not called by the existing advisory `DelegationService`; its fixed role allowlist, validation and non-production prompts remain unchanged. Configuration eligibility is not proof of enforcement on runtime actions. `OrganizationTools` remains static, informational and not a trusted authority; it must not be used as actionable authorization without reconciliation to trusted context.
- Existing process-local financial and runtime storage, operational configuration, and live provider behavior are outside this evaluation. No live or billable tests were authorized or performed. The source and test inspection is scoped to the EMP-005 diff and directly coupled composition and safeguards, not an exhaustive audit of the entire platform.
- CI artifacts have limited retention. This document records run identifiers, SHA and comparator output, but does not replace the downloadable full CTRF/TRX and build logs. A green run cannot prove test semantics or production readiness.

## Final acceptance recommendation

**Reject acceptance at the evaluated revision and await human approval.** F1, F2 and F3 prevent satisfying the authorized scope despite 1,382 passing isolated tests. Preserve the existing financial/provider/delegation controls and $0.00 restriction in any separately authorized follow-up. No merge or issue closure is authorized by this evaluation.
