# FIN-BUDGET-001A final design assessment

**Historical initial-design assessment:** This snapshot predates approved ADR-015 through ADR-019 and R1/R2 remediations. The former BUD-A-042 ambiguity is resolved by ADR-015; current R2 contract and regression status is in `R2/04-FINAL-REMEDIATION-REPORT.md` and `R2/03-FINAL-ACCEPTANCE-TRACEABILITY.md`. The original recommendation and baseline below are historical and are not current branch or verification evidence.

## Disposition

**DESIGN PACKAGE COMPLETE; NOT READY TO IMPLEMENT B OR ACTIVATE PROVIDER SPENDING UNTIL OWNER DECISIONS AND INDEPENDENT ACCEPTANCE.** Repository evidence confirms the existing gate is the right mandatory boundary and the current architecture supplies reusable pure monetary-bound and actual-cost calculators. It does not currently implement budget reservations, runtime trusted cost-policy resolution, verified real-request input bounds, durable identity attribution or settlement ownership. The design specifies a process-local atomic reservation authority, but no runtime behavior was changed or accepted.

## Evidence summary

- Starting repository: `main`, commit `a5e44fdbebe5ce6e0e4042941512002079c91332`; pre-task worktree clean.
- Accepted FIN-PRICING-002E commit `37b753488a31a05f2fd48eb8f118910ed65e5383` and final acceptance docs commit `ef6f174ce8dc5d06c5c4e6f18717e38f00918e7e` are ancestors of HEAD.
- Executed deterministic baseline: 1,146 passed, 0 failed, 0 skipped. Full rebuild: 0 errors, 34 warnings; incremental build: 0 warnings, 0 errors.
- FIN-BOUND-002A assessment shows no verified input upper bound and incomplete billing coverage. Current input calculator returns Estimated/null verified maximum; runtime rejects AllowEstimates. Actual provider path remains blocked.
- FIN-PRICING-002E FIA accepted with limitations; FIA-CLOSE-001 remains in force. Financial recorder is not budget ledger; Unknown exposure remains unknown; process-local only; no invoice reconciliation.
- Proposed branch `feature/FIN-BUDGET-001` absent locally/remotely. No branch state changed.

## Proposed architecture and critical invariants

One `InMemoryBudgetReservationStore` singleton behind an Application port is shared by all four keyed agent clients. One gate-facing budget service uses trusted organization/employee mapping, trusted monetary-bound policy resolution and existing `IRequestCostBoundCalculator`; the existing gate validates serialized content and verified token facts, binds reservation ownership to `ProviderRequestAuthorizationContext`, atomically consumes authorization, marks dispatch, then reaches terminal transport. `UsageTrackingChatClient` provides original recorded usage to a settlement service that recalculates through existing `IActualUsageCostCalculator`. Existing recorder/aggregator remain separate.

For both organization and employee, `Available = Limit - Settled - Outstanding`; `Reserved`, `Dispatched` and `Unresolved` retain the full hold. Both accounts mutate atomically. No estimates, unknowns, false-zero values, or arbitrary `UsageCostRecord` authorize release. Possible dispatch ends no-dispatch release eligibility. Full over-bound amount is settled without clamp and causes incident/suspension. All financial arithmetic checked; snapshots defensive; audit commit is atomic with state.

## Acceptance and unresolved decisions

Traceability in document 12: **57 PASS / 1 PARTIAL / 0 FAILED / 0 BLOCKED / 0 DEFERRED**, for design criteria only. BUD-A-042 is partial: owner must choose prior-period unresolved exposure treatment. Other explicit owner decisions: actual organization/employee budgets and approval authority; comprehensive billable-coverage evidence; incident resolution authority and suspension clearing; exact suspension scope. These are not filled with illustrative values.

No new external dependencies. Durable persistence, multi-instance protection, restart recovery, invoice reconciliation, M1 employees/authentication, production inference and live requests remain deferred or prohibited. Synthetic fixtures may test logic but cannot authorize a real provider call.

## Recommendation

**No-Go for FIN-BUDGET-001B until** an independent reviewer accepts these design artifacts and the owner explicitly decides BUD-A-042 and any configuration/incident behavior required by B. If accepted, B may implement only the atomic process-local store and deterministic tests on an authorized branch. Do not start C/D activation or actual provider traffic until verified request-specific input bounds and billing coverage exist, separate human authorization is given, and E/F acceptance succeeds. Keep issues #119 and #20 open; do not close or advance them in this assignment.