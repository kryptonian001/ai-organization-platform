# FIN-BUDGET-001B-R2 — Corrected acceptance traceability

## Register basis and limits

This is a 114-entry R2 reconciliation sourced from the accepted A requirement table, binding ADR-001–019, carry-forward obligations, the four R2 findings, the six original TEST-B obligations, and 20 deterministic B verification groups. Sequential row numbers are register indices only; they are not normative BUD-B identifiers.

The historical B/R1 register is preserved and superseded for R2 acceptance. Its 114 count combined categories and its R1-VG-01–06 labels did not preserve TEST-B-001–006. The repository and issue #120 description/comments contain no authoritative original BUD-B-001 through BUD-B-114 definitions. This table therefore corrects traceability using available authoritative sources; it does not claim that unavailable original BUD-B definitions were recovered.

Disposition describes only B storage implementation/evidence. It does not claim C/D/E integration or upgrade the accepted A design's independent disposition. Evidence paths are relative to `docs/evaluations/FIN-BUDGET-001/` unless stated otherwise.

## A. Accepted design requirements (1–58)

| # | Requirement | B/R2 disposition |
|---:|---|---|
| 1 | BUD-A-001 — Actual repository baseline established. | PASS: `B/R2/02-FINAL-VERIFICATION.md`; 1,235 starting identities and warning baseline recorded. |
| 2 | BUD-A-002 — Predecessor acceptance documentation inspected. | PASS: accepted A specification and R2 acceptance sources informed the implementation. |
| 3 | BUD-A-003 — Approved architectural decisions preserved. | PASS: all 19 binding ADRs are separately reconciled in rows 59–77. |
| 4 | BUD-A-004 — Existing repository source reconciled. | PASS: existing calculators, records, validators, ports, and test conventions are used; no pricing formula is duplicated. |
| 5 | BUD-A-005 — Existing provider gate reused. | Boundary preserved; actual gate/runtime integration remains C/E and is not claimed. |
| 6 | BUD-A-006 — Existing conservative bound calculator reused. | PASS at storage boundary only; invocation/provenance remains trusted host/C. |
| 7 | BUD-A-007 — Existing actual financial calculator reused. | PASS at record-validation boundary; actual recalculation/orchestration remains D. |
| 8 | BUD-A-008 — Estimated financial authority excluded. | PASS: unknown/estimated actual does not settle and bound exposure remains. |
| 9 | BUD-A-009 — Verified input restriction preserved. | PASS structurally using existing verified-input contract; storage does not prove calculator provenance. |
| 10 | BUD-A-010 — Real-provider activation remains blocked. | PASS: no activation or provider request; $0.00 expenditure for this work. |
| 11 | BUD-A-011 — Trusted organization identity used. | PASS: canonical policy organization is required for admission and safe attribution. |
| 12 | BUD-A-012 — Trusted employee identity used. | PASS: employee mapping and exact allocation membership are enforced. |
| 13 | BUD-A-013 — Missing/conflicting identities rejected. | PASS: mismatch is rejected without owner or exposure; rejected audit avoids untrusted attribution. |
| 14 | BUD-A-014 — Trusted budget policy schema enforced. | PASS structurally: immutable approved snapshot and material identity/reference comparison; approval strings are not proof. |
| 15 | BUD-A-015 — Trusted monetary-bound policy resolution enforced. | PASS structurally; authoritative resolver/calculator invocation remains C. |
| 16 | BUD-A-016 — Unverified billing coverage rejected. | PASS structurally; external provider coverage cannot be independently established here. |
| 17 | BUD-A-017 — Organization/employee atomicity enforced. | PASS: one synchronization boundary and candidate-state publication; concurrency/failure tests. |
| 18 | BUD-A-018 — Available-balance invariant enforced. | PASS: checked four-component exposure; genuine overflow paths and snapshots tested. |
| 19 | BUD-A-019 — Outstanding exposure invariant enforced. | PASS: ordinary, carry and dispute buckets derive from one authoritative reservation state. |
| 20 | BUD-A-020 — Reservation ownership enforced. | PASS with qualification: private process-local owner capability; not a defense against malicious in-process code. |
| 21 | BUD-A-021 — Duplicate reservation behavior defined. | PASS: complete financial replay equivalence; no owner on duplicate. |
| 22 | BUD-A-022 — Conflicting reservation behavior defined. | PASS: request tombstone conflict retains original exposure and does not transfer ownership. |
| 23 | BUD-A-023 — Lifecycle transition matrix enforced. | PASS for B store transitions; provider-call orchestration remains C/E. |
| 24 | BUD-A-024 — Authorization consumption coordinated. | PASS at store boundary; runtime authorization-context integration remains C. |
| 25 | BUD-A-025 — Dispatch boundary enforced. | PASS at store boundary, including committed time; gate use remains C/E. |
| 26 | BUD-A-026 — Confirmed no-dispatch release restricted. | PASS: owner and safe evidence required; only Reserved can release. |
| 27 | BUD-A-027 — Release after possible dispatch forbidden. | PASS: dispatched, unresolved, or settled exposure cannot use pre-dispatch release. |
| 28 | BUD-A-028 — Unknown usage protection retained. | PASS: unknown/estimated evidence does not remove the conservative hold. |
| 29 | BUD-A-029 — Cancellation protection preserved. | Store retains dispatched exposure; runtime cancellation/finalization remains C/D. |
| 30 | BUD-A-030 — Failed/incomplete execution protection retained. | PASS at store boundary: unresolved transition retains full bound. |
| 31 | BUD-A-031 — Streaming settlement semantics supported. | Request tombstone lookup exists; actual streaming finalization remains D/E. |
| 32 | BUD-A-032 — Per-call/tool-loop reservation supported. | Store request identities support separate reservations; gate/tool-loop integration remains C/E. |
| 33 | BUD-A-033 — Authoritative settlement inputs required. | PASS at storage correlation boundary; original-record retrieval/recalculation remains D. |
| 34 | BUD-A-034 — Known-zero distinguished from unknown. | PASS: validated KnownZero posts zero; estimated/unknown retains exposure. |
| 35 | BUD-A-035 — Duplicate settlement idempotent. | PASS: accepted replay does not post expenditure twice. |
| 36 | BUD-A-036 — Conflicting settlement protection preserved. | PASS: accepted actual and original evidence remain distinct from max-based dispute protection. |
| 37 | BUD-A-037 — Full over-bound actual posted. | PASS: actual is not clamped; incident/suspension evidence is retained atomically. |
| 38 | BUD-A-038 — Suspension semantics preserved. | PASS: organization and affected employee suspension persists across periods and successful settlements. |
| 39 | BUD-A-039 — Operational failures surfaced. | PASS: explicit operational results, fail-closed latch, retained evidence where publishable, fault tests. |
| 40 | BUD-A-040 — Primary provider exception preserved. | Provider runtime was not changed; cleanup/exception orchestration remains C/D. |
| 41 | BUD-A-041 — UTC monthly periods enforced. | PASS: UTC month keys and exact boundary/max-month tests. |
| 42 | BUD-A-042 — Prior-period unresolved exposure carried. | PASS: original-period attribution, late settlement and deduplicated carry are tested. |
| 43 | BUD-A-043 — Checked monetary arithmetic used. | PASS on tested sums/subtractions and component totals; decimal precision limitations are stated. |
| 44 | BUD-A-044 — Audit atomicity preserved. | PASS: candidate audit is validated before same-state publication; injected failures are covered. |
| 45 | BUD-A-045 — Immutable snapshots returned. | PASS: copied collections, no owner token, and dispatch/conflict provenance validation. |
| 46 | BUD-A-046 — Project dependency direction preserved. | PASS: no project-reference or dependency change. |
| 47 | BUD-A-047 — Shared authority lifetime retained. | Store is a single process-local authority; production singleton composition remains E. |
| 48 | BUD-A-048 — Store fails closed when authority is unavailable. | PASS for missing policy, regression, suspension and operational latch; startup/DI remains E. |
| 49 | BUD-A-049 — Deterministic concurrency evaluated. | PASS for organization/employee capacity, ownership, dispatch, settlement and rollover races. |
| 50 | BUD-A-050 — Actual contracts compile. | PASS: full test-project rebuild compiles Contracts, Application, Infrastructure and tests. |
| 51 | BUD-A-051 — Abstraction/dependency footprint minimal. | PASS: no dependency, generic transaction framework, or unrelated service added. |
| 52 | BUD-A-052 — Implementation phases preserved. | PASS: B only; C–F were not started. |
| 53 | BUD-A-053 — Durable persistence deferred. | PASS: process-local state only. |
| 54 | BUD-A-054 — Production activation restrictions preserved. | PASS: no production registration/activation or provider gate change. |
| 55 | BUD-A-055 — Zero provider expenditure. | PASS with qualification: no provider call; external billing telemetry was not queried. |
| 56 | BUD-A-056 — Unauthorized repository changes avoided. | PASS: only authorized budget source/tests and R2 evidence changed; no branch, commit, push, or issue action. |
| 57 | BUD-A-057 — Remaining decisions/limits identified. | PASS: trusted-host, calculator, provider, durable, and orchestration boundaries are stated. |
| 58 | BUD-A-058 — Independent review handoff produced. | PASS: `B/R2/CHATGPT-BRIEF.md`; independent disposition remains pending. |

## B. Binding architectural decisions (59–77)

| # | Requirement | B/R2 disposition |
|---:|---|---|
| 59 | BUD-ADR-001 — Dedicated process-local reservation store. | PASS: separate in-memory store; usage recorder is not repurposed. |
| 60 | BUD-ADR-002 — Atomic organization/employee enforcement. | PASS: candidate publication within one private synchronization boundary. |
| 61 | BUD-ADR-003 — Reservation mandatory at existing provider gate. | Boundary preserved; gate integration remains C/E. |
| 62 | BUD-ADR-004 — Existing conservative bound authority only. | PASS structurally; no formula duplication or calculator invocation claim. |
| 63 | BUD-ADR-005 — Verified input and provider blocker preserved. | PASS structurally; provider activation remains blocked. |
| 64 | BUD-ADR-006 — Trusted temporary organization/employee mapping. | PASS: one-to-one mapping and canonical request scope. |
| 65 | BUD-ADR-007 — USD and UTC monthly accounting. | PASS: USD-only accounting and UTC period semantics. |
| 66 | BUD-ADR-008 — Uncertain dispatch exposure retained. | PASS: only confirmed pre-dispatch release releases a hold. |
| 67 | BUD-ADR-009 — Existing actual calculator remains authority. | PASS at record boundary; invoking/recalculating remains D. |
| 68 | BUD-ADR-010 — Full over-bound accounting and incident. | PASS: full amount, incident, and suspension are retained. |
| 69 | BUD-ADR-011 — Existing recorder/aggregator roles preserved. | PASS: neither recorder nor aggregator changed. |
| 70 | BUD-ADR-012 — Durability/cross-instance coordination deferred. | PASS: no persistence or distributed coordination added. |
| 71 | BUD-ADR-013 — Synthetic-only and zero spend. | PASS with no external billing telemetry qualification. |
| 72 | BUD-ADR-014 — No production inference activation. | PASS: no provider gate or production composition change. |
| 73 | BUD-ADR-015 — Carry prior exposure without duplication. | PASS: derived buckets and maximum dispute protection; rollover/replay tests. |
| 74 | BUD-ADR-016 — Human CEO sole initial approval authority. | Boundary preserved; synthetic strings are not treated as proof of approval. |
| 75 | BUD-ADR-017 — Suspension persists across periods. | PASS: organization/employee suspension is not period-scoped or auto-cleared. |
| 76 | BUD-ADR-018 — Explicit evidence-qualified CEO resolution only. | PASS by non-implementation: no automatic resolution path was added. |
| 77 | BUD-ADR-019 — Immutable approved monthly policy; deny without it. | PASS: missing policy denies admission; historical qualifying settlement remains possible. |

## C. Accepted carry-forward obligations (78–84)

| # | Requirement | B/R2 disposition |
|---:|---|---|
| 78 | BUD-CF-001 — Rejected dispatch audit reflects actual lifecycle. | PASS: unchanged state is reported; audit tests validate actual states. |
| 79 | BUD-CF-002 — Validate provenance/lifecycle/exposure/snapshot period. | PASS: constructors and candidate/snapshot checks; failure does not partially publish. |
| 80 | BUD-CF-003 — Compile actual contracts. | PASS: full rebuild, zero errors. |
| 81 | BUD-CF-004 — C prevents request-ID-only consumption bypass. | DEFERRED TO C: no authorization runtime change in B. |
| 82 | BUD-CF-005 — Trusted timestamps and stale policy evidence. | PASS for storage timestamps/dispatch; runtime integration remains C. |
| 83 | BUD-CF-006 — D completes evidence correlation/conflict deduplication. | PASS for store correlation/qualification; original record retrieval/recalculation remains D. |
| 84 | BUD-CF-007 — E gate integration, concurrency and composition. | Store concurrency is tested; gate/application composition remains E. |

## D. Independent R2 source findings (85–88)

| # | Finding | B/R2 disposition |
|---:|---|---|
| 85 | BUD-B-R2-001 — Sensitive rejected provenance / unresolved reason. | PASS: audit attribution is canonical-or-null; finite reason vocabulary and fixed reference; actual audit values inspected. |
| 86 | BUD-B-R2-002 — Committed dispatch chronology. | PASS: committed immutable timestamp, atomic publication, snapshot checks and settlement ordering. |
| 87 | BUD-B-R2-003 — Atomic critical fallback evidence. | PASS: candidate validation and single publication; latch remains independent; failed fallback reports non-publication. |
| 88 | BUD-B-R2-004 — Newly qualifying equivalent conflict evidence. | PASS: qualification upgrade, max protection, original evidence and accepted actual preserved without duplicate posting. |

## E. Original deterministic verification gaps (89–94)

| # | Original identifier and meaning | B/R2 disposition |
|---:|---|---|
| 89 | TEST-B-001 — Organization capacity verification. | PASS: mathematical implication documented with assumptions; policy sum constraint, defense-in-depth check, exact-capacity/admission/exposure/suspension tests. Proof, source inspection and execution are distinguished. |
| 90 | TEST-B-002 — Actual checked monetary arithmetic. | PASS: real Available, settled aggregate, dispute aggregate and component-total overflow paths; no partial financial publication. Decimal precision limits documented. |
| 91 | TEST-B-003 — Actual suspension enforcement. | PASS: organization suspension blocks admission and pending dispatch for a non-affected employee; suspension persists after rollover/settlement. |
| 92 | TEST-B-004 — Complete carry-forward verification. | PASS: settled/current/carry/dispute organization buckets equal employee sums; each bucket is attributed and late settlement removes only applicable carry. |
| 93 | TEST-B-005 — Malformed provenance verification. | PASS: malformed monetary bound and settlement evidence reject without owner/partial exposure; rejection audit inputs are inspected. |
| 94 | TEST-B-006 — Complete failure-window verification. | PASS: every current `BudgetStoreFailurePoint` is referenced by deterministic tests; preparation, audit, publication, fallback, retry and unchanged-state outcomes are covered. |

## F. Deterministic B verification groups (95–114)

| # | Verification group | B/R2 evidence/disposition |
|---:|---|---|
| 95 | UTC period contract and exact month/max-date boundaries. | PASS: `BudgetPeriodRejectsDefaultAndHandlesUtcMonthBoundariesAndMaximumMonth`. |
| 96 | Organization exact capacity and admission contention. | PASS: `OrganizationContentionNeverExceedsSharedCapacity`; exact aggregate capacity is exercised. |
| 97 | Independent employee allocation enforcement. | PASS: `EmployeeContentionCannotExceedTheSelectedEmployeeAllocation`. |
| 98 | Organization/employee exposure bucket reconciliation. | PASS: `OrganizationAndEmployeeExposureBucketsReconcileAcrossRolloverAndSuspension`; all four buckets reconcile. |
| 99 | Request uniqueness, financial replay equivalence and owner secrecy. | PASS: duplicate/conflict race and replay tests return at most one owner capability. |
| 100 | Authorization consumption chronology and replay. | PASS: admission/issuance/consumption/expiry cases retain prior valid evidence on rejection. |
| 101 | First-dispatch linearization, timestamp commit and duplicate immutability. | PASS: only first successful transition may authorize; publication failure/duplicate preserve the timestamp invariant. |
| 102 | Release/dispatch terminal ordering. | PASS: `DispatchAndConfirmedReleaseCannotBothCommitForOneReservation` and failure tests. |
| 103 | Rejected audit and unresolved-reason secrecy. | PASS: sensitive supplied fields, canonical/null identity, supported reason and GUID owner formats inspected. |
| 104 | Dispatch-to-usage-to-calculation chronology and snapshot evidence. | PASS: before/equal/after dispatch boundaries plus lifecycle validation and late/clock cases. |
| 105 | Known-zero, calculated, estimated and unknown settlement. | PASS: only validated actual settles; unknown/estimated retains bound. |
| 106 | Accepted settlement idempotency. | PASS: concurrent/equivalent accepted replay posts actual once. |
| 107 | Conflict equivalence, qualification upgrade and max protection. | PASS: accepted and pre-acceptance qualification upgrades; invalid replay, retry and audit assertions. |
| 108 | Full over-bound actual, incident and suspension. | PASS: amount is not clamped; organization and employee suspension is retained. |
| 109 | Prior-period carry, late settlement and financial clock regression. | PASS: rollover, exact attribution, delayed settlement and regression tests. |
| 110 | Real checked monetary overflow and atomic state. | PASS: four genuine arithmetic paths; accepted actual, outstanding hold and prior disputes remain unchanged on failure. |
| 111 | Ordinary operation failure windows and retry. | PASS: reservation, consumption, dispatch, release, unresolved, settlement and conflict preparation/audit/publication seams. |
| 112 | Critical protection and fallback failure windows. | PASS: normal preparation/publication failure, atomic fallback success, fallback preparation/audit-validation/publication failures, latch and retry. |
| 113 | Immutable snapshots, lifecycle evidence and capability secrecy. | PASS: defensive snapshots include dispatch/conflict evidence but never owner capability. |
| 114 | Full-suite baseline and safety boundary. | PASS: 1,269 executions; 1,261 identities; 0 baseline identities removed; 34 warning sites unchanged; 0 provider calls/$0.00. |

## Count reconciliation

| Sourced category | Entries |
|---|---:|
| Accepted A requirements | 58 |
| Binding architectural decisions | 19 |
| Accepted carry-forward obligations | 7 |
| R2 source findings | 4 |
| Original TEST-B gaps | 6 |
| Deterministic B verification groups | 20 |
| **Total** | **114** |

No row authorizes provider calls, real allocations, production activation, durable storage, automatic incident resolution, issue closure, or work on FIN-BUDGET-001C–F.
