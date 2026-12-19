# FIN-BUDGET-001B-R1 — Acceptance traceability register (114 rows)

**Purpose:** Individual traceability for the B/R1 remediation. Row numbers are register indices, not new normative architectural IDs. The 114 entries comprise the 58 accepted A requirements, 19 binding ADRs, 7 carry-forward obligations, 9 R1 findings, 6 verification gaps, and 15 deterministic B verification groups. A PASS here means the B implementation/boundary is verified only to the evidence stated; it does not upgrade design-only acceptance or authorize future C–F work.

**Evidence files:** normative contract `A/05-BUDGET-CONTRACT-SPECIFICATION.md`; accepted design `A/R2/05-FINAL-INDEPENDENT-ARCHITECTURAL-ACCEPTANCE.md`; requirement table `A/R2/03-FINAL-ACCEPTANCE-TRACEABILITY.md`; invariants `A/04-FINANCIAL-MODEL-AND-INVARIANTS.md`; lifecycle `A/06-RESERVATION-LIFECYCLE-AND-DISPATCH.md`; settlement `A/08-SETTLEMENT-AND-FINANCIAL-INCIDENTS.md`; evaluation `A/10-DETERMINISTIC-EVALUATION-STRATEGY.md`; findings and tests `B/R1/01-REMEDIATION-AND-FINDINGS.md` and the three B financial test classes.

## A. Accepted design requirements (1–58)

| # | Requirement | B/R1 disposition and evidence |
|---:|---|---|
| 1 | BUD-A-001 — Establish actual repository baseline. | PASS: branch/HEAD, SDK, target, tests, identities, and rebuild recorded in `02-FINAL-VERIFICATION.md`. |
| 2 | BUD-A-002 — Inspect predecessor acceptance evidence. | PASS: accepted A/R2 documents and actual source authorities were read; trace links preserved here. |
| 3 | BUD-A-003 — Preserve approved architectural decisions. | PASS: B-only implementation retains all 19 decisions; see rows 59–77. |
| 4 | BUD-A-004 — Reconcile existing repository source. | PASS: actual calculator, record, validator, port and test contracts are used; no invented pricing API. |
| 5 | BUD-A-005 — Reuse existing provider gate. | B boundary preserved; gate/runtime integration is C/E, not claimed implemented. |
| 6 | BUD-A-006 — Reuse conservative cost calculator. | PASS at storage boundary: existing policy/result structure validated; no pricing formula changed; calculator invocation/provenance remains trusted host/C. |
| 7 | BUD-A-007 — Reuse actual-cost calculator. | PASS at storage boundary: existing financial records/validator used; authoritative recalculation remains D. |
| 8 | BUD-A-008 — Exclude estimated financial authority. | PASS: estimated/unknown settlement remains unresolved with full hold; settlement tests. |
| 9 | BUD-A-009 — Preserve verified-input restriction. | PASS: verified input evidence is required structurally; store does not convert an estimate into a bound. |
| 10 | BUD-A-010 — Keep real-provider activation blocked. | PASS: no activation or provider call; zero local provider expenditure. |
| 11 | BUD-A-011 — Use trusted organization identity. | PASS: immutable policy and mapping scope validated; admission uses canonical organization. |
| 12 | BUD-A-012 — Use trusted employee identity. | PASS: one-to-one mapping and exact allocation set validated. |
| 13 | BUD-A-013 — Reject missing/conflicting identities. | PASS: request correlation and mapping validation reject mismatches; no owner/exposure on rejection. |
| 14 | BUD-A-014 — Define trusted budget policy schema. | PASS structurally: immutable approved-policy snapshot and complete material-value comparison; approval strings alone are not proof. |
| 15 | BUD-A-015 — Define trusted monetary-bound policy resolution. | PASS structurally: complete bound policy provenance compared; authoritative resolver and calculator invocation remain C. |
| 16 | BUD-A-016 — Reject unverified billing coverage. | PASS structurally: required coverage evidence checked; external billing authority remains unproven and blocked. |
| 17 | BUD-A-017 — Enforce organization/employee atomicity. | PASS: candidate-state publication under one lock; contention and fault tests cover no partial exposure. |
| 18 | BUD-A-018 — Enforce available-balance invariant. | PASS: checked four-bucket exposure calculation; account snapshots verify organization and employee values. |
| 19 | BUD-A-019 — Enforce outstanding-exposure invariant. | PASS: reservation/carry/dispute mutually exclusive buckets derived from authoritative reservation state. |
| 20 | BUD-A-020 — Enforce reservation ownership. | PASS with qualification: cryptographic in-process capability, no duplicate owner; process-local only, not a defense against malicious in-process code. |
| 21 | BUD-A-021 — Define duplicate reservation behavior. | PASS: identical replay has no owner; test covers exact and concurrent duplicate request. |
| 22 | BUD-A-022 — Define conflicting reservation behavior. | PASS: same ID with changed financial provenance conflicts and retains original exposure. |
| 23 | BUD-A-023 — Enforce lifecycle transition matrix. | PASS for implemented B transitions; provider-call orchestration remains C/E. |
| 24 | BUD-A-024 — Coordinate authorization consumption. | PASS at store boundary: trusted evidence bound to reservation and persisted before dispatch; actual context integration is C. |
| 25 | BUD-A-025 — Enforce dispatch boundary. | PASS at store boundary: only first Reserved→Dispatched result may transmit; gate use remains C/E. |
| 26 | BUD-A-026 — Restrict confirmed no-dispatch release. | PASS: only original owner and safe evidence reference release Reserved state; replay is idempotent. |
| 27 | BUD-A-027 — Forbid release after possible dispatch. | PASS: dispatch/settlement/unresolved lifecycle cannot use pre-dispatch release. |
| 28 | BUD-A-028 — Preserve unknown usage exposure. | PASS: unknown/estimated evidence does not release the full bound. |
| 29 | BUD-A-029 — Preserve cancellation protection. | B store retains dispatched exposure; runtime cancellation orchestration remains C/D. |
| 30 | BUD-A-030 — Preserve failed/incomplete execution exposure. | PASS at store boundary: explicit unresolved state retains bound; provider/stream finalization remains D. |
| 31 | BUD-A-031 — Define streaming settlement semantics. | B lookup uses request tombstone without owner capability; actual streaming finalization remains D/E. |
| 32 | BUD-A-032 — Enforce per-call/tool-loop reservation. | Store supports unique request tombstones; gate/tool-loop integration remains C/E. |
| 33 | BUD-A-033 — Use authoritative settlement inputs. | PASS at storage correlation boundary; original-record retrieval and actual recalculation remain D. |
| 34 | BUD-A-034 — Distinguish known-zero from unknown. | PASS: only validated KnownZero at exact zero settles zero; estimates remain unresolved. |
| 35 | BUD-A-035 — Make duplicate settlement idempotent. | PASS: accepted replay and concurrent duplicate post actual exactly once. |
| 36 | BUD-A-036 — Preserve conflicting settlement protection. | PASS: accepted actual retained, dispute protection deduplicated, conflict replay distinct. |
| 37 | BUD-A-037 — Post full over-bound actual. | PASS: actual not clamped; over-bound amount is posted and incident/suspension recorded. |
| 38 | BUD-A-038 — Maintain suspension semantics. | PASS: over-bound/conflict suspension is organization+employee scoped and persists across periods. |
| 39 | BUD-A-039 — Surface operational failures. | PASS: explicit operational results, retained holds/evidence, and fault-injection tests; no success-shaped settlement on failure. |
| 40 | BUD-A-040 — Preserve primary provider exception. | Provider cleanup/finalization is outside B; no runtime behavior was changed. |
| 41 | BUD-A-041 — Enforce UTC month period semantics. | PASS: UTC month keys, exact boundaries, and 9999-12 edge are deterministic. |
| 42 | BUD-A-042 — Carry unresolved prior-period exposure. | PASS: reservation-bound carry and dispute carry are derived and deduplicated; rollover/late-settlement tests. |
| 43 | BUD-A-043 — Use checked monetary arithmetic. | PASS: sums/subtractions use checked arithmetic; preparation fault leaves no partial publication. |
| 44 | BUD-A-044 — Make audit atomic with mutations. | PASS: candidate state and audit publish together; failure tests assert no accepted financial event on failed publication. |
| 45 | BUD-A-045 — Return immutable snapshots. | PASS: defensive collection copies, no owner token, and explicit period/clock fields. |
| 46 | BUD-A-046 — Preserve project dependency direction. | PASS: changes stay in existing Contracts/Infrastructure/test projects; no package/reference change. |
| 47 | BUD-A-047 — Use one shared authority lifetime. | PASS at store implementation boundary; production singleton composition remains E. |
| 48 | BUD-A-048 — Fail closed when authority is unavailable. | PASS in store for missing policy, regression, fail-closed latch, suspension and operational errors; application startup/DI remains E. |
| 49 | BUD-A-049 — Evaluate deterministic concurrency. | PASS for organization/employee contention, duplicate request/settlement, dispatch, and rollover races using controlled synchronization. |
| 50 | BUD-A-050 — Compile complete contracts. | PASS: full rebuild compiles Contracts, Application, Infrastructure and test project; no proposed-domain stubs added. |
| 51 | BUD-A-051 — Keep abstraction/dependency footprint minimal. | PASS: no new dependency or transaction framework. |
| 52 | BUD-A-052 — Map implementation phases. | PASS: B scope only; C–F explicitly remain out of scope. |
| 53 | BUD-A-053 — Defer durable persistence. | PASS: process-local state only; no persistence added. |
| 54 | BUD-A-054 — Preserve production activation restrictions. | PASS: no real-provider requests or production activation. |
| 55 | BUD-A-055 — Preserve zero provider expenditure. | PASS with qualification: no provider call was made; no independent external billing telemetry was queried. |
| 56 | BUD-A-056 — Avoid unauthorized repository changes. | PASS: only the listed budget implementation/tests and R1 evidence changed; no branch, commit, push or issue action. |
| 57 | BUD-A-057 — Identify remaining decisions/limits. | PASS: calculator/CEO evidence limits and C/D/E/durability boundaries are explicitly documented. |
| 58 | BUD-A-058 — Produce independent review handoff. | PASS: `03-INDEPENDENT-REVIEW-HANDOFF.md` supplied; reviewer disposition remains pending. |

## B. Binding architectural decisions (59–77)

| # | Requirement | B/R1 disposition and evidence |
|---:|---|---|
| 59 | BUD-ADR-001 — Dedicated process-local budget reservation store. | PASS: separate InMemoryBudgetReservationStore; no usage-recorder ledger. |
| 60 | BUD-ADR-002 — Atomic organization and employee enforcement. | PASS: one private lock and candidate publication; contention/failure tests. |
| 61 | BUD-ADR-003 — Reservation is mandatory at existing provider gate. | Boundary preserved only; gate integration remains C/E. |
| 62 | BUD-ADR-004 — Existing conservative bound authority only. | PASS structurally; no formula duplication; trusted invocation remains C. |
| 63 | BUD-ADR-005 — Preserve verified-input restriction and provider blocker. | PASS: malformed/estimated evidence rejected; no provider activation. |
| 64 | BUD-ADR-006 — Trusted temporary organization/employee mapping. | PASS: normalized one-to-one mapping and exact request correlation checks. |
| 65 | BUD-ADR-007 — USD and UTC monthly accounting. | PASS: USD-only snapshots/policies and UTC periods. |
| 66 | BUD-ADR-008 — Retain uncertain-dispatch exposure. | PASS: dispatch uncertainty retains bound; only confirmed pre-dispatch release removes it. |
| 67 | BUD-ADR-009 — Existing authoritative actual calculator settles. | PASS at record boundary; invoking/recalculating remains D. |
| 68 | BUD-ADR-010 — Full over-bound amount and incident. | PASS: full amount is posted; incident and suspension are atomic. |
| 69 | BUD-ADR-011 — Preserve recorder/aggregator responsibilities. | PASS: neither recorder nor aggregator changed or repurposed. |
| 70 | BUD-ADR-012 — Defer durability and cross-instance coordination. | PASS: no persistence/distributed mechanism added. |
| 71 | BUD-ADR-013 — Synthetic-only and $0.00 spend. | PASS with telemetry qualification in row 55. |
| 72 | BUD-ADR-014 — No production inference activation. | PASS: no provider gate or production composition changes. |
| 73 | BUD-ADR-015 — Carry prior outstanding/disputed exposure without duplication. | PASS: derived four-bucket accounting; rollover and conflict tests. |
| 74 | BUD-ADR-016 — Human CEO is initial budget approval authority. | Boundary preserved; code strings are not treated as proof; only synthetic policies used. |
| 75 | BUD-ADR-017 — Cross-period organization/employee suspension. | PASS: store suspension state is not month-scoped. |
| 76 | BUD-ADR-018 — Explicit evidence-qualified CEO resolution; no automatic clearing. | PASS by non-implementation: no automatic resolution path added; approved resolution workflow remains future trusted authority. |
| 77 | BUD-ADR-019 — Explicit immutable monthly policy; no policy means deny admission. | PASS: missing-month admission denied; historical settlement remains permitted. |

## C. Accepted carry-forward obligations (78–84)

| # | Requirement | B/R1 disposition and evidence |
|---:|---|---|
| 78 | BUD-CF-001 — Rejected dispatch audit reflects actual lifecycle. | PASS: dispatch rejection preserves unchanged current state; audit test. |
| 79 | BUD-CF-002 — Validate provenance/lifecycle/exposure/snapshot period before publication. | PASS: constructors and store candidate/snapshot checks; period/malformed-bound tests. |
| 80 | BUD-CF-003 — Compile actual implemented contracts. | PASS: full project rebuild, 0 errors. |
| 81 | BUD-CF-004 — C prevents request-ID-only consumption bypass. | DEFERRED TO C: no authorization runtime changes in B/R1. |
| 82 | BUD-CF-005 — Trusted timestamps and stale policy evidence. | PASS for B store timestamps and dispatch/approval boundaries; C runtime integration deferred. |
| 83 | BUD-CF-006 — D completes evidence correlation/conflict deduplication. | B storage correlation/deduplication verified; D original-record retrieval/recalculation deferred. |
| 84 | BUD-CF-007 — E gate integration, concurrency and composition. | Store-level concurrency tested; gate/application composition deferred to E. |

## D. Confirmed R1 source findings (85–93)

| # | Requirement | B/R1 disposition and evidence |
|---:|---|---|
| 85 | BUD-B-R1-001 — Financial clock watermark. | PASS: independent monotonic watermark, rejected-operation and rollback tests. |
| 86 | BUD-B-R1-002 — Settlement/conflict replay semantics. | PASS: explicit equivalent-conflict result and false-settlement regression. |
| 87 | BUD-B-R1-003 — Critical failure evidence retention. | PASS: immutable unaccepted evidence, retry/fallback/fail-closed tests. |
| 88 | BUD-B-R1-004 — Complete duplicate reservation equivalence. | PASS: all immutable financial inputs compared; terminal tombstone ordering tested. |
| 89 | BUD-B-R1-005 — Structural monetary-bound validation. | PASS with limitation: structural policy/calculation checks only; no provenance proof or duplicated formula. |
| 90 | BUD-B-R1-006 — Reservation-before-consumption chronology. | PASS: issuance/admission/consumption/evaluation/expiry ordering tested. |
| 91 | BUD-B-R1-007 — Settlement region and chronology. | PASS: requested/usage/actual region and available timestamps correlated. |
| 92 | BUD-B-R1-008 — Audit lifecycle fidelity. | PASS: explicit rejection/replay classifications and unchanged lifecycle assertions. |
| 93 | BUD-B-R1-009 — Safe evidence-reference and owner-capability boundary. | PASS: unsafe references rejected; token absent from returned audit/snapshot evidence. |

## E. Deterministic verification gaps closed (94–99)

| # | Requirement | B/R1 disposition and evidence |
|---:|---|---|
| 94 | R1-VG-01 — Clock rollback/month/expiry boundaries. | PASS: fixed March/April UTC boundary, rollback, expiry, snapshot and late settlement tests. |
| 95 | R1-VG-02 — Consumption temporal/lifecycle edges. | PASS: before, exact admission, after, expiry, future and conflicting cases. |
| 96 | R1-VG-03 — Duplicate request provenance matrix. | PASS: table-driven same-ID/same-amount provenance mutations and instant normalization. |
| 97 | R1-VG-04 — Malformed bound matrix. | PASS: table-driven store rejection with no owner or exposure mutation. |
| 98 | R1-VG-05 — Settlement region/chronology matrix. | PASS: table-driven required/missing/mismatch and calculation-time cases. |
| 99 | R1-VG-06 — Failure evidence/audit/retry observability. | PASS: injected preparation/publication/fallback failures and immutable snapshot access. |

## F. Deterministic B verification groups (100–114)

| # | Verification group | B/R1 disposition and evidence |
|---:|---|---|
| 100 | Period value contract: default, invalid date, UTC conversion, exact exclusive end and 9999-12. | PASS: `BudgetPeriodRejectsDefaultAndHandlesUtcMonthBoundariesAndMaximumMonth`. |
| 101 | Organization capacity exactness and contention. | PASS: exactly two admissions under 0.002 capacity; full org amount observed. |
| 102 | Employee allocation independent of organization headroom. | PASS: selected employee cap blocks while other organization capacity remains. |
| 103 | Request-ID race and single owner capability. | PASS: one created handle maximum; duplicate/conflict returns no owner. |
| 104 | First-dispatch linearization and repeated denial. | PASS: concurrent dispatch test authorizes exactly one first transition. |
| 105 | Release/dispatch mutually exclusive terminal ordering. | PASS: controlled release-first and dispatch-first schedules. |
| 106 | Authorization consumption persisted before dispatch. | PASS: missing, forged, repeated, conflicting and valid consumption are covered. |
| 107 | Candidate-state failure atomicity and checked exposure. | PASS: reservation/dispatch/settlement publication faults preserve original state and hold. |
| 108 | Immutable monthly policies and approval/effectivity boundaries. | PASS: duplicate identity/month, exact allocations, approval start and expiry tests. |
| 109 | Known-zero versus estimated/unknown settlement. | PASS: zero posts zero; estimated evidence remains unresolved with full hold. |
| 110 | Full over-bound actual, incident and suspension. | PASS: amount not clamped; both scopes suspend; replay does not duplicate. |
| 111 | Settlement duplicate and conflicting-evidence races. | PASS: one accepted posting, one dispute, no repeated exposure. |
| 112 | Prior-period carry and late settlement during rollover. | PASS: original-month attribution, exact carry removal and new-period admission race. |
| 113 | Defensive snapshots, clock distinctions and capability secrecy. | PASS: immutable copies, period context, watermark fields and no owner-token disclosure. |
| 114 | Audit identity/state validation and complete suite baseline. | PASS: audit events validated; 1,243 executions pass; 1,235 identities; 0 of 1,138 baseline identities removed. |

## Register totals

| Classification | Count |
|---|---:|
| Accepted A requirements | 58 |
| Binding architectural decisions | 19 |
| Carry-forward obligations | 7 |
| R1 source findings | 9 |
| Verification gaps | 6 |
| Deterministic B verification groups | 15 |
| **Total** | **114** |

No row authorizes provider calls, real allocations, production activation, durable storage, incident auto-resolution, or work on FIN-BUDGET-001C–F. Independent review and issue disposition remain pending.
