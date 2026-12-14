# Financial model and invariants

## Policy and accounting scope

One configured organization, a one-to-one trusted agent-key/employee mapping, USD and UTC calendar months. Actual limits are not approved. Only immutable policies approved through the CEO-controlled change/review process are host-approved; synthetic policies are test-only, and production-authorized policy status is absent. Startup loads a finite collection of explicit monthly policies. No current-month policy means deny new reservations; no automatic renewal, hot reload or invented allocation. Existing dispatched reservations remain eligible for trusted settlement independently of current policy availability.

Each policy explicitly binds one organization, one `BudgetPeriod`, an organization limit and one employee allocation for each mapped employee. Reject missing or extra allocations, duplicate policy IDs/months, overlapping effective intervals, non-USD/negative/overflowing amounts, incomplete identity mapping, malformed dates and invalid approval provenance. No `$10` or other sample amount is authorized.

## Authoritative authorization components

For organization or employee account `a`, admission period `p`, define disjoint amounts from unique reservation/incident identities:

```text
SettledAmount(a,p)     = sum(accepted actual charges whose reservation period is p)
CurrentOutstanding(a,p)= sum(bound amount for active non-disputed reservations with reservation period p)
PriorPeriodCarry(a,p)  = sum(active non-disputed reserved exposure with reservation period < p)
DisputeExposure(a,p)   = sum(one open dispute-protection amount per reservation, any origin period)
Available(a,p)         = Limit(a,p) - SettledAmount(a,p)
                         - CurrentOutstanding(a,p) - PriorPeriodCarry(a,p)
                         - DisputeExposure(a,p)
```

The bucket selector is mutually exclusive for each exposure unit: active ordinary hold for a reservation is in CurrentOutstanding **or** PriorPeriodCarry, never both. When a material conflict promotes that hold to dispute protection, remove the hold from its ordinary bucket and add a single DisputeExposure for the reservation. A previously accepted actual remains in SettledAmount while its separate dispute protection coexists. Dispute protection for one underlying request is deduplicated and is the maximum of the original reservation bound and any competing evidence-qualified actual candidate, not a sum of repeated copies. An invalid/unqualified candidate never authorizes settlement; preserve at least the original bound as dispute protection.

All four components are recomputed from immutable policy, reservation lifecycle, accepted actual and incident/dispute records; do not maintain a separately mutable balance. Use checked `decimal` for every sum/subtraction. Any overflow aborts without partial org/employee/audit mutation. A negative available amount caused by carried exposure or a dispute is a capacity denial, **not automatically an over-bound provider incident**. A fully authoritative over-bound actual is settled in full, creates an incident and suspends the organization and affected employee.

Every request must fit both organization and employee Available in the selected current policy. One store lock/atomic publication changes both accounts and audit together or neither. Sufficient capacity never overrides a suspension. Suspensions are cross-period overlays and survive until CEO-approved explicit resolution.

## Lifecycle and dispute representation

Reservation lifecycle is Reserved, Dispatched, Settled, Released or Unresolved. Accepted actual settlement, its source/evidence, dispute protection, financial incident and account suspension are orthogonal immutable state, not encoded by overwriting the lifecycle status. Ordinary exposure: Reserved/Dispatched/Unresolved non-disputed reservations retain their full bound. A qualifying settlement replaces that ordinary hold with full actual in the original reservation period (known zero settles to zero). An open dispute moves the applicable ordinary hold to DisputeExposure; when it follows an accepted settlement, preserve the accepted actual and add separate protection. One conflict record/incident per reservation is extended with distinct evidence; repeat-identical evidence cannot add protection again.

`Released` is only evidence-qualified pre-dispatch no-transmission. Unknown, estimated, incomplete, unsupported, failed, cancelled or invalid usage never becomes zero and never releases a possible-dispatch hold. Store/audit failures leave the prior exposure and suspension effective. See documents 05, 06 and 08 for contracts, transition protocol and conflict resolution.

## Period boundary, policy availability and carry-forward

`BudgetPeriod` keys year/month in UTC. For every month except the final representable `9999-12`, interval is `[start of month UTC, start of next month UTC)`. At the exact end, assign the next month. `9999-12` has no representable exclusive DateTimeOffset end; represent this boundary with `EndExclusiveUtc = null` and test membership by converted UTC year/month, never by overflowing `AddMonths`. `default(BudgetPeriod)` is invalid and rejected at every policy, request, store and snapshot entry.

Reservation retains its original period, approved budget policy snapshot and monetary bound policy/calculation evidence. At new-period admission, carry all still-outstanding Reserved, Dispatched and Unresolved exposures from every earlier period; carry active disputes once in DisputeExposure. A cleanup, settlement, stream or audit failure cannot erase the source reservation and therefore cannot erase its deduplicated carry. Do not carry settled historical expenditure as outstanding. When a qualifying actual resolves an older reservation, atomically add actual to SettledAmount in the original period, remove its ordinary carry/dispute protection from current authorization as appropriate, preserve immutable history, and leave unrelated incidents/suspensions open.

At exact month change, select only that month’s one pre-approved immutable policy. Duplicate IDs/months, overlapping effective policy windows, or ambiguous resolution fail startup; absent/expired/out-of-window policy denies new reservations. It does not prevent lookup/finalization of an already-dispatched reservation. Carry greater than the next limit yields negative Available and denies new reservations; it does not fabricate a new over-bound incident. Provider invoice month/currency attribution is separate and not established by this internal reservation ledger.

BUD-ADR-015 and BUD-ADR-019 are CEO-approved; the former BUD-A-042 ambiguity is resolved. No automatic suspension clearing or budget/policy mutation is permitted; resolution requirements are in 03 and 08.