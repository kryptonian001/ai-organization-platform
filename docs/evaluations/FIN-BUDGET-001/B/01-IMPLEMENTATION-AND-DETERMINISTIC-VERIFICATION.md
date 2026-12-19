# FIN-BUDGET-001B implementation and deterministic verification

**Scope:** FIN-BUDGET-001B / #120 only. This report records local implementation and verification; it is not independent acceptance. Provider-gate integration, settlement orchestration, real application composition, durable storage, and incident resolution remain outside B.

## Implementation

Implemented the 38 normative public declarations in `src/Organization.Contracts/Financial/BudgetContracts.cs` and `src/Organization.Application/Interfaces/Financial/IBudgetReservationContracts.cs`. Existing financial calculators, usage records/validators, authorization-context runtime, provider gate, recorders, configuration, and application composition were not modified. No package or external dependency was added.

`src/Organization.Infrastructure/Financial/InMemoryBudgetReservationStore.cs` implements the approved store port with one synchronization boundary and candidate-state publication. It validates canonical synthetic monthly policy and request/bound provenance; enforces trusted organization/employee identity mapping; retains private unpredictable owner capabilities and request tombstones; commits reservation, consumption, first-dispatch, release, unresolved, settlement, dispute, incident, suspension, and audit changes under the same lock; and derives the four exposure components from retained reservation records using checked arithmetic. Operation timestamps come from `TimeProvider`.

The store enforces:

`Available = Limit - SettledAmount - CurrentOutstanding - PriorPeriodCarry - DisputeExposure`

Organization and employee capacity are evaluated independently. Reserved, Dispatched, and Unresolved holds remain attributable to their original UTC month and carry forward once. Accepted actual expenditure posts in full to that original month. Distinct dispute evidence is protected by the maximum of the original bound and qualifying candidate amounts, not by repeated summation. Missing current-month policy denies new admission without preventing qualifying settlement of an existing dispatch.

## Localized contract and result refinements

These changes preserve the accepted architecture and correct specific representation or consistency issues:

1. `BudgetReservationSnapshot` carries an explicit exposure-evaluation period and rejects lifecycle/exposure/provenance combinations inconsistent with that period. `BudgetAccountSnapshot` checks reservation scope and period before publication (BUD-CF-002).
2. `SettlementConflictEvidence.AcceptedSettlement` is nullable so a pre-acceptance dispute is representable without fabricating an accepted actual record. A failed over-bound publication retains its validated candidate privately while keeping the original hold and suspending both scopes; distinct subsequent evidence commits a conflict with null accepted-settlement evidence and maximum-based dispute protection.
3. Rejected-dispatch audit validation requires the actual unchanged lifecycle state. The store records the reservation's real prior/resulting state rather than inventing Reserved (BUD-CF-001).
4. `BudgetSettlementResult.Settled` is true for `OverBoundIncident`: the full actual was committed even though the incident and suspensions also committed. The disposition still distinguishes this outcome from ordinary settlement and from operational failure.
5. Settlement correlation is validated before duplicate/conflict classification. Equivalent accepted-settlement replay also validates the supplied financial wrapper against its actual record; mismatched usage or amount evidence is rejected without creating a conflict or changing the accepted posting.

The existing source APIs were used directly. In particular, verified input uses the repository's `InputTokenBound.IsVerified`, and usage correlation uses `FinancialUsageCostRecordValidator`; no replacement pricing or actual-cost calculator was introduced. Human CEO approval, trustworthy provider no-send evidence, and authoritative recalculation cannot be proven from arbitrary in-process strings/DTOs and remain trusted host/C/D responsibilities.

## Deterministic verification

Baseline evidence was collected on branch `feature/FIN-BUDGET-001`, HEAD `e817cf6a2775f2c95c249ff3b999b8e3df32cdc1`, with a clean initial worktree. SDK `11.0.101`; target framework `net10.0`.

| Gate | Command / selector | Result |
|---|---|---|
| Starting regression | `dotnet test tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-restore --verbosity minimal` | 1,146 passed; 0 failed; 0 skipped |
| Starting test discovery | `dotnet test tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-restore --list-tests --verbosity quiet` | 1,138 identities |
| Current test identity comparison | Same `--list-tests` command; compare normalized `AgentEvaluationTests.*` identities with `%TEMP%\fin-budget-001b-baseline-tests.txt` | 1,169 current; 0 baseline identities removed; 31 added financial identities |
| Focused B tests | Visual Studio Test Explorer; `BudgetReservationStoreTests`, `BudgetSettlementStoreTests`, `BudgetStoreFailureTests` | 31 passed; 0 failed; 0 skipped |
| Full deterministic regression | Visual Studio Test Explorer; project `AgentEvaluationTests` | 1,177 executions passed; 0 failed; 0 skipped; 1,169 discovered |
| Full project rebuild | `dotnet build tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-restore --verbosity minimal -t:Rebuild` | Build succeeded; 0 errors; 34 warnings, matching the recorded baseline warning count. No warning was emitted from the new financial source or tests. The rebuild compiled Contracts, Application, Infrastructure, and the test project. |

Focused tests cover UTC periods and invalid trust-boundary values; mapping and policy set validation, approval/effective/expiry instants and defensive copying; organization/employee admission contention and request-ID races; capability ownership, consumption and dispatch lifecycle; release and unresolved exposure; missing monthly policy; known-zero, estimated, duplicate, conflicting and over-bound settlement; rollover/late-settlement contention; snapshot context/copying; and injected preparation/publication failures. The tests use synthetic fixtures only.

The full regression retained every discovered baseline test identity. The difference between discovered identities and executed runs is consistent with the baseline's eight theory-expanded executions.

## Carry-forward obligations

- **BUD-CF-001:** rejected dispatch preserves the actual lifecycle state in its audit event; tested for Reserved and already-Dispatched attempts, with release/settlement/unresolved dispatch denial.
- **BUD-CF-002:** reservation provenance, lifecycle/exposure exclusivity, and explicit snapshot period/scope are validated before publication; mismatched period construction and snapshot failure are tested.
- **BUD-CF-003:** actual Contracts, Application, Infrastructure, and test projects rebuild successfully with no proposed-domain stubs.
- **BUD-CF-005 (B portion):** admission and dispatch timestamps are internally obtained; stale/future/conflicting authorization evidence and policy approval/effectivity boundaries are rejected. C's gate/runtime portion remains future work.

## Safety boundaries and limitations

- The store is process-local. It does not provide restart recovery, cross-instance coordination, or durable audit.
- A policy's approval strings are not independent proof of human CEO approval. Only synthetic policies were used; no actual budget/allocation approval or production-authorized policy was created.
- `ReleaseConfirmedNoDispatch` validates owner and lifecycle and requires a reference; it does not prove external transport behavior from that string. C must provide trusted no-send evidence.
- The store checks settlement structure and correlation but does not independently retrieve original usage or recalculate cost. D owns that authority and orchestration.
- Storage-level dispatch tests establish a single first-transition authorization result only. They do not prove provider-gate integration, at-most-one terminal provider send, or real application composition.
- No provider request was made; provider expenditure for this work is `$0.00`. No incident-resolution workflow, automatic suspension clearing, branch change, commit, push, or issue closure occurred.
