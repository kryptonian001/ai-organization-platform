# FIN-BUDGET-001 implementation roadmap

This roadmap follows GitHub issues #120–#124 as recorded in the original design. No later task is authorized by this remediation; each depends on prior acceptance and human approval. This task does not close #119 or parent #20. R1 adds binding ADR-015–019 without expanding this task into B–F implementation.

| Sequence / issue | Scope and artifact | Entry condition / exit evidence |
|---|---|---|
| A / #119 | This package: repository assessment, trusted contracts, state machine, policy/identity, settlement/incident design, tests strategy, owner decisions. | Exit: independent architectural acceptance of these docs, owner resolves rollover/suspension/config decisions as required, branch availability/authorization separately resolved. No runtime behavior is accepted here. |
| B / #120 | `Organization.Infrastructure/Financial/InMemoryBudgetReservationStore`, application ports/contracts as approved, atomic org+employee accounting, lock, snapshots, audit, reservation uniqueness and transitions. | A accepted; owner-approved initial period/rollover and limit validation semantics. Exit: deterministic store and contention/overflow/duplicate assertions, no partial updates, baseline preserved. |
| C / #121 | Mandatory `OpenAIRequestGateHandler` integration; request-bound policy resolution and verified-bound block; owner handle + authorization binding/consumption; dispatch marker; no-dispatch release only. | B accepted; verified input blocker remains fail-closed. Exit: synthetic transport proves no bypass/zero sends on rejection, single-owner sends and conservative uncertain dispatch. |
| D / #122 | Trusted original usage lookup, `IActualUsageCostCalculator` settlement, known-zero vs unknown, unresolved exposure, recorder coexistence, over-bound incident and primary exception preservation. | C accepted. Exit: actual financial evidence only, duplicates/conflicts and streams/cancellation/disposal/financial failures safe; incidents full amount and suspend. |
| E / #123 | Deterministic concurrency/security/DI integration evaluation; tests for all scopes, real WebAPI composition using synthetic transport, tool loops, streaming, rollover, bypasses, missing deps, regression/warning/network evidence. | D accepted. Exit: all acceptance assertions verified, identities preserved, no live calls, explicit limitation disposition. |
| F / #124 | Independent review of implementation, tests, consumer boundaries, CI/isolation and evidence; fix confirmed defects only with authorization; final financial integrity acceptance. | E evidence complete. Reviewer must be independent of implementation and re-run relevant suite. Exit: accepted report, owner approval and separately authorized administrative closure. |

## Separation invariants

- B owns only process-local atomic state; it must not alter provider request authorization or send requests.
- C owns the final provider gate protocol and reservation ownership. It must not infer settlement or enable estimates.
- D owns settlement from authoritative usage and actual calculator; it must not create second pricing math or repurpose recorder/aggregator.
- E evaluates claims and composition; synthetic provider transports only. No actual provider request, spend, production activation or durable store.
- F is independent acceptance; no implementation delegation in this assignment. Any follow-on implementation work remains subject to each issue’s explicit authorization and approvals.

## Deferred scope

Durability, cross-instance coordination, invoice reconciliation, restart recovery, employee/authentication foundation, production provider activation, live token calibration, payment or pricing policy changes, and new dependencies are excluded. Completing A–F alone does not authorize them.

## R1 mandatory gates for any later task

- Policies are immutable, finite and explicitly CEO-approved per UTC month; no auto-renewal, default allocation or runtime mutation. Missing next-period policy denies new reservation while preserving prior exposure and allowing qualifying settlement of existing dispatches.
- Carry Reserved, Dispatched and Unresolved exposure, plus distinct deduplicated dispute exposure, across periods. Apply eventual actual to original period and remove carry atomically.
- Dispatch authorization is a one-shot result; only the atomic first Reserved→Dispatched transition permits one terminal send. Authorization consumption is required store state, not audit-only evidence.
- Settlement is request-correlated and independent of dispatch ownership/AsyncLocal lifetime. Keep accepted actual, conflicting evidence, dispute protection, incident and suspension orthogonal.
- CEO-authorized incident resolution requires qualifying evidence, correlated identities, accounting adjustments where needed and explicit suspension disposition. Until that is implemented, suspension remains safely active.
- Keep execution synthetic-only; real allocations are unapproved and production inference remains prohibited.