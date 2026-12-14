# Approved architectural decisions and unresolved approvals

The following BUD-ADR decisions were approved by the human project owner and are binding for this design and B–F. They are preserved without reinterpretation.

| ADR | Binding decision | Design consequence |
|---|---|---|
| BUD-ADR-001 | Dedicated process-local budget reservation store | Separate from `IFinancialUsageRecorder`; one singleton authority per host process. |
| BUD-ADR-002 | Atomic organization and employee budget enforcement | One store operation atomically changes both account exposures or neither. |
| BUD-ADR-003 | Mandatory reservations within existing provider request gate | Gate denies before terminal transport if any policy, identity, bound or reservation dependency is missing. |
| BUD-ADR-004 | Authoritative conservative request cost bounds | Call existing `IRequestCostBoundCalculator` with trusted verified facts and approved policy only. |
| BUD-ADR-005 | Verified-input requirement and real-provider execution blocker | Estimates and safety multipliers are not bounds. No live path until independently verified billable input and cost coverage are established. |
| BUD-ADR-006 | Trusted temporary organization and employee identity mapping | Startup-controlled single organization and explicit key-to-employee map; no caller/model identity trust. |
| BUD-ADR-007 | USD and UTC calendar-month periods | One `yyyy-MM` UTC period per reservation; exact `[month start, next month start)` semantics. |
| BUD-ADR-008 | Retain reservations after uncertain provider dispatch | Do not release after dispatch marker for missing usage, failures, cancellation, incomplete stream, disposal or financial failures. |
| BUD-ADR-009 | Authoritative actual calculation for settlement | Recalculate original correlated usage through `IActualUsageCostCalculator`; only Calculated/KnownZero qualifies. |
| BUD-ADR-010 | Actual cost above bound is a financial incident | Record full actual amount, retain immutable reservation facts, create incident and suspend affected spending; never clamp. |
| BUD-ADR-011 | Preserve financial recorder and aggregation responsibilities | Existing recorder remains usage-cost evidence store; aggregator remains reporting. Neither becomes budget authority. |
| BUD-ADR-012 | Defer durability and cross-instance enforcement | No SQL/EF/distributed state or restart guarantee in this initiative. |
| BUD-ADR-013 | Synthetic-only execution and $0.00 provider expenditure | Tests use deterministic synthetic handlers; no actual provider calls or paid evaluation. |
| BUD-ADR-014 | Prohibit production inference activation on completion | Completion of A–F does not activate inference, authorize deployment or live billing. Separate explicit authorization required. |

## Not approved

No organization limit, employee allocation, production amount, policy approval evidence source, incident-resolution workflow, cross-period carry-forward rule, durable persistence, multi-instance deployment, production inference, input-bound mechanism, or provider invoice reconciliation is approved by these ADRs. Historical illustrative `$10` amounts are expressly **not** authorized policies. Configuration must reject absent or placeholder amounts and cannot default to a spend-enabled policy.

## Additional owner decisions required before their affected implementation

1. **Rollover:** decide whether unresolved prior-period exposure reduces new-period authorization. Recommendation and options are in document 04. Until approved, no rollover implementation may permit old unknown exposure to disappear.
2. **Over-bound resolution:** approve exact human authority and evidence for clearing organization/employee suspension, incidents and disputed amounts; no automatic recovery or limit increase.
3. **Suspension scope:** approve whether an organization-level incident blocks all employee calls (recommended) and whether affected employees also remain individually suspended across periods (recommended).
4. **Budget values/configuration owner:** nominate an authorized administrator/change-control reference and actual initial USD caps/allocations before the host may reserve any positive cost.
5. **Policy evidence:** approve evidence that establishes comprehensive billing coverage and verifies each policy approval (including provider/model/tier/endpoint/modality/retry/tool/charges/effective dates), not just an approval-reference string or catalog availability.
6. **Real provider gate:** provide independently verified request-specific input upper-bound evidence and billable semantics, plus separate authorization to run production inference; the current OpenAI path cannot meet this.

No item above is silently resolved by this document. Design PASS values do not imply owner approval or runtime implementation.