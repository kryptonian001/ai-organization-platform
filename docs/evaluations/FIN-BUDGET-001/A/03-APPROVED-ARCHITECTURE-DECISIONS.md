# Approved architectural decisions and remaining approvals

BUD-ADR-001–014 remain binding and unchanged from the original owner-approved table. The human CEO subsequently approved BUD-ADR-015–019 for this design remediation. All nineteen are binding; none grants production inference or authorizes actual financial allocations.

| ADR | Binding decision | Design consequence |
|---|---|---|
| BUD-ADR-001 | Dedicated process-local budget reservation store | Separate from `IFinancialUsageRecorder`; one singleton authority per process. |
| BUD-ADR-002 | Atomic organization and employee enforcement | Both account components mutate atomically or neither does. |
| BUD-ADR-003 | Mandatory reservation at existing provider gate | Missing policy, identity, verified bound, budget authority or store fails closed before transport. |
| BUD-ADR-004 | Reuse authoritative conservative cost bounds | Existing `IRequestCostBoundCalculator` only; host-trusted verified facts and approval evidence required. |
| BUD-ADR-005 | Preserve verified-input restriction and real-provider blocker | Estimate/safety multiplier is never a bound; real provider remains disabled pending verification. |
| BUD-ADR-006 | Trusted temporary organization/employee mapping | Host-controlled exact mapping; no model, tool or caller identity authority. |
| BUD-ADR-007 | USD and UTC calendar-month periods | Explicit UTC period key, `[start,end)` boundaries. |
| BUD-ADR-008 | Retain exposure after uncertain dispatch | No post-dispatch release from missing usage, failure, cancellation, stream incompletion or accounting failure. |
| BUD-ADR-009 | Existing authoritative actual calculator settles | Recalculate original correlated usage via `IActualUsageCostCalculator`; accept only qualifying actual/known-zero. |
| BUD-ADR-010 | Over-bound actual is a financial incident | Preserve full actual, original bound, incident and suspension; no clamping. |
| BUD-ADR-011 | Preserve recorder and aggregation roles | Financial recorder remains evidence store; aggregator remains reporting, neither is budget authority. |
| BUD-ADR-012 | Defer durability and cross-instance coordination | No SQL/EF/distributed store, restart or multi-instance guarantee. |
| BUD-ADR-013 | Synthetic-only evaluation; $0.00 external spend | No live provider requests or billable tests. |
| BUD-ADR-014 | No production inference activation upon completion | A–F completion is not deployment or live-spend permission. |
| BUD-ADR-015 | Carry all outstanding prior-period exposure into current authorization | Carry Reserved, Dispatched, Unresolved and disputed exposure; never carry already settled historical spend; deduplicate each exposure per account. |
| BUD-ADR-016 | Human CEO is sole initial organization budget approval authority | Host configuration is trusted only through CEO-controlled human change/review; strings, agent policies and arbitrary config do not prove approval. Amounts remain unapproved. |
| BUD-ADR-017 | Over-bound results and material settlement conflicts suspend organization and affected employee | Suspension is cross-period and blocks new reservations/dispatch authorization until resolved. |
| BUD-ADR-018 | Incident resolution requires CEO approval and authoritative evidence | Correlate incident/reservation, document any accounting adjustment and explicit suspension disposition; no automatic clearing, budget increase or permission escalation. UI/workflow may be deferred while safe suspension persists. |
| BUD-ADR-019 | New reservations require an explicit pre-approved immutable monthly policy | Host loads a finite multi-period policy set; no renewal/default allocation. Missing current-period policy denies new holds, while qualifying settlement of existing dispatched reservations remains allowed. |

## Authority and policy limits

No actual organization limit or employee allocation is approved. Historical illustrative `$10` amounts are not policies. Human CEO approval is evidenced by the controlled source/configuration change and review record for the initial prototype; an arbitrary `ApprovalReference`, configuration field, or structurally valid policy alone is not proof. Do not add a cryptographic signing service or new authentication platform. Host trust is an operational boundary and does not claim cryptographic non-repudiation.

The complete monthly policy set is immutable for process lifetime, keyed to one organization and UTC month. Reject duplicate month/policy identities, overlapping effective policies and unrecognized employee allocations. Do not hot-reload. Preserve the verified-input, complete-billing-coverage and no-live-provider blockers; a CEO-approved budget policy does not by itself authorize a provider call.

## Remaining explicit restrictions

Actual budget values, monetary-bound approval/coverage evidence, a verified request-specific input-token bound, production authorization and provider billing semantics remain unavailable or unauthorized. Incident clearing remains a design-only path requiring CEO authority, qualifying financial evidence, reservation/incident correlation, explicit accounting adjustments, and explicit suspension disposition. No design classification means runtime implementation or financial allocation approval.