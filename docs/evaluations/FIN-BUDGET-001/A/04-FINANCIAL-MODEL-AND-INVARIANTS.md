# Financial model and invariants

## Scope

One explicitly configured organization, existing trusted employee identities, USD, and UTC calendar-month limits. No spending amounts are approved. `BudgetPolicy` contains the host-supplied organization cap and one explicit per-employee allocation per recognized employee and period. Missing/duplicate/unknown mappings, negative or unrepresentable amounts, unsupported currency, expiry, or allocation sum above organization cap reject the entire policy at startup. No implicit default or illustrative dollar amount is spendable.

## Accounting state

For account `a` and period `p`, persisted authoritative components are the policy limit, cumulative evidence-qualified settled actual amount, and reservation states/amounts. There is no independently mutable `AvailableBalance` field.

```text
OutstandingReserved(a,p) = sum(reservation.BoundAmount
  where reservation covers a,p and state in {Reserved, Dispatched, Unresolved})
Available(a,p) = BudgetLimit(a,p) - SettledAmount(a,p) - OutstandingReserved(a,p)
```

A request must have `BoundAmount <= Available(organization,p)` **and** `BoundAmount <= Available(employee,p)`. Both conditions and both state changes are one atomic transition. Calculations are checked `decimal`; overflow is a rejected operation with no partial mutation. Negative available balance can occur only after a fully authoritative over-bound actual settlement; the affected accounts are immediately suspended and no further reservation is permitted.

`SettledAmount` includes only completed authoritative actual amounts, including known zero (zero contributes zero). Unknown, estimated, incomplete, unpriced, unsupported, invalid or conflicting cost records do not become zero and do not reduce the hold. Periodic totals are reconstructed from immutable policy + settled entries + live reservation entries, with incident and audit overlays.

## State and exposure effects

- `Reserved`, `Dispatched`, `Unresolved`: full conservative bound contributes to outstanding exposure.
- `Released`: no exposure; legal only after affirmative proof of no possible provider transmission while still Reserved and owner-held.
- `Settled`: bound removed from outstanding reservation; full evidence-qualified actual amount added to settled. Preserve the original bound, calculation and policy snapshot as immutable history.
- Actual above bound: settle the full amount, classify incident and suspend organization plus employee (recommended). Do not cap the amount at the hold.
- Repeated equivalent operations are monetary no-ops; conflict must not reduce protection. After conflicting settlement evidence follows a prior settlement, preserve prior evidence, restore at least the original bound as unresolved exposure and suspend until authoritative resolution.

Audit events for each accepted state change are committed with the same store mutation. A missing audit write means the monetary mutation does not commit. Rejection events are appended under the store lock; if audit cannot be committed, report operational failure and do not grant reservation. Snapshots are immutable copies, never live mutable collections.

## Period definition and rollover

A period key is `(year, month, "USD", organizationId)` and covers `[00:00:00 UTC on day 1, 00:00:00 UTC first day of next month)`. Use injected `TimeProvider.GetUtcNow()` once at admission; convert that instant to UTC, and assign the period containing the instant. At the exact exclusive end boundary, the next month applies. Reservation retains the original period for settlement even if completion occurs in another month. Settlement and historical pricing use request occurrence/effective context, not the current month or current pricing.

Unresolved prior-period reservations remain protected and cannot be erased by month creation. The owner has not chosen if/how they reduce a new-month allowance. Choices:

| Option | Behavior | Risk |
|---|---|---|
| Period-local only | Old reservation remains in its old ledger period; new month gets full limit. | New month can spend again while prior unknown exposure may still be billed: double-exposure risk. |
| Carry unresolved encumbrance (recommended) | For authorization, unresolved prior-period bound also encumbers current period (and subsequent periods until authoritative resolution); settle to original period, release carry atomically only on resolution. | Conservative temporary double encumbrance and reduced new-month availability; requires explicit rules against counting the same carry twice within one current snapshot. |
| Suspend affected account until resolved | Preserve prior hold and deny new-period requests for affected scope. | Safe but may indefinitely block useful work; needs operational owner resolution. |

Recommendation: carry only unresolved exposure, not already settled historic spend; apply one deduplicated carry liability per reservation to current authorization, and keep original settlement attribution. If calculation conflict exists, keep the same exposure suspended; never roll it off by time. **BUD-A-042 remains PARTIAL pending explicit owner approval.**

Internal reservation periods are budget-control periods, not provider invoice periods. Provider invoice attribution remains outside this model; exact request/usage dates and provider billing evidence are separately recorded.