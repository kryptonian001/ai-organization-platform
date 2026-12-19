# Deterministic evaluation strategy for FIN-BUDGET-001B–001E

All future tests are synthetic and deterministic. No provider API calls or credentials are needed. Preserve the 1,146 currently passing test identities exactly; add assertions rather than replace/rename. xUnit v3 4.0.4 is installed; use `TestContext.Current.CancellationToken` where supported. Concurrency tests use `Barrier`, `CountdownEvent`, `ManualResetEventSlim`, `TaskCompletionSource` with `RunContinuationsAsynchronously`, or controlled schedules—never arbitrary sleeps.

## R2 proposed-contract verification boundary

R2 compiled all 38 proposed public types extracted from normative document 05 against the repository `Organization.Contracts` and `Organization.Application` projects under `net10.0`; there were no proposed-domain stubs, excluded declarations, or implementation doubles. The isolated executable passed 50 deterministic value-contract assertions covering `BudgetPeriod`, single-organization policy selection/approval timing, dispatch-result shape, financial components, audit rejection identity, immutable account/reservation snapshots, and no owner-token exposure. The exact source hashes, command, and output are recorded in `R2/02-COMPLETE-CONTRACT-COMPILATION.md`.

This is syntax/type consistency and in-process value behavior only. It does not test or prove atomic store behavior, provider gate enforcement, authorization race safety, terminal-send ownership, settlement integration, suspension/incident mutations, real composition, external delivery exactly-once behavior, or concurrency. Those require implementation and tests in B-E; do not treat this R2 harness as acceptance evidence for them.

## Requirement-level assertion matrix

| Scenario | Future task | Required observable assertions |
|---|---|---|
| Organization exhaustion | B | Reservation at exact available amount succeeds; next positive amount denied; org and employee snapshots unchanged on denial. |
| Employee exhaustion | B | Employee cap blocks even while org has headroom; another employee’s availability remains unchanged. |
| Concurrent contention | B/E | Barrier releases N contenders against capacity for K; exactly K commit, org and each employee totals never exceed limits; no partial mutation. |
| Duplicate request race / conflicting request | B/E | Same request GUID concurrently yields one handle maximum; all others no handle; changed identity/bound under same ID conflicts and cannot reduce hold or transfer ownership. |
| Partial mutation prevention / arithmetic overflow | B | Inject boundary decimals; checked sum/available/settlement overflow returns explicit failure; both account aggregates, reservations, suspension and audit remain pre-operation snapshot. |
| Invalid / missing / ambiguous / expired policy | C | Startup or admission rejects; terminal send count is 0; no authorization consumption unless reservation was already bound then revoked; no spend-cap defaults. |
| Unverified input bounds | C/E | `Estimated` (including positive estimate) and null maximum reject; `Verified` synthetic fixture admits only in test host; real calculator production composition remains blocked. |
| Missing employee allocation / unknown identity | C/E | Each unknown/missing org/employee, normalized collision, mismatched request identity denies and zero sends; no fallback to agent name. |
| Authorization expiration | C | Expire between initial check/reserve/consume using fake `TimeProvider`; no terminal send, no handle replay; pre-dispatch release only with valid owner/no-send evidence. |
| Cancellation before dispatch | C/E | Cancel at each deterministic protocol seam before marker; no send; owner releases hold or explicit cleanup failure leaves hold; auth cannot replay. |
| Cancellation after possible dispatch | C/D/E | Cancel after marker or from synthetic transport; no release; reservation is unresolved and remains in available-balance calculation. |
| Unknown actual usage | D | Null evidence, unsupported/estimated/invalid result leaves full bound outstanding; zero is never inferred; new request cannot consume that exposure. |
| Known-zero settlement | D | Complete evidence -> `KnownZero` -> release hold once; exact zero contributes no settled amount; repeated identical operation does not mutate twice. Missing evidence is not KnownZero. |
| Duplicate / conflicting settlement | D/E | Identical replay no-ops; conflict retains first evidence, restores bound/unresolved protection, suspends accounts and logs deduplicated incident; no extra capacity becomes available. |
| Over-bound actual | D | Store full amount above bound (not clamped), original bound retained, period actual increments correctly, incident once and both scopes suspended; no next reservation. |
| Monthly rollover | B/E | Fake clock exact last tick of month and exact next-month boundary; period key changes once, settlement remains original period, old holds never vanish. Validate each owner-approved carry strategy. |
| Prior-period unresolved exposure | B/E | For selected approved policy, carry is deduplicated and affects new-month authorization; resolution removes carry atomically; unapproved policy must block rollout. |
| Tool-loop accounting | C/E | Synthetic agent invokes multiple model turns; each underlying provider send has unique request/reservation, same shared org/employee authority, each settled/held independently; no one-per-agent reservation. |
| Streaming complete/incomplete/disposal | C/D/E | Lazy start; initial send marks dispatch; complete actual evidence settles; partial, early dispose, canceled, duplicate usage and disposal failure leave unresolved; original provider exception survives cleanup failure. |
| Real app composition | E | Start actual `Program` composition with synthetic terminal transport; all four agent clients share one store; no registration silently bypasses gate; missing budget dependency/config fails startup. |
| Bypass prevention | C/E | Raw/native/alternate endpoint/transport/client surfaces cannot reach terminal transport without gate; invalid payload, disabled policy, missing auth or forged handle yields exactly zero sends. |
| Financial recorder failure | D/E | Usage/financial recorder failure after possible dispatch does not release hold; independent settlement can only derive from recorded original evidence; primary provider exception remains thrown. |
| Budget settlement/audit failure | B/D/E | Fault-injected store/audit commit has no partial mutation; hold remains; no request permitted beyond remaining exposure; error is explicit, never masked by caller cancellation. |
| Dependency versions / test cancellation | E | No added dependency; test suite discovers included tests (not excluded `Budget/**` accidentally); cancellation token flows in xUnit v3 tests. |

## Deterministic contention harness

For N attempts, precompute identical trusted policy and unique request identity except explicit duplicate-race case. Use a `Barrier(N + controller)` so all workers reach reserve immediately before one release. Collect every result, then take one immutable snapshot. Assert successful creation count, exact sum of bounds, org/employee available formula, request-index uniqueness, owner-token uniqueness, no partial updates for denied workers, and audit one-to-one with committed mutation. Repeat with exact-boundary decimals and opposing ordering controlled by gates. Never assert a particular thread wins unless the schedule explicitly orders it.

## Evidence and reporting

B–E must retain command, SDK, target framework, test discovery count, pass/fail/skip, warning count, network-isolation method, synthetic send count and changed-test-name comparison. If a failure indicates baseline environmental issue, preserve raw output and distinguish it from regressions; do not normalize test identities. E must validate actual WebAPI DI composition in addition to isolated service unit tests. F performs independent review and is not delegated to an implementation author.

## R2 deterministic acceptance extensions for B-E

| Scenario | Future task | Required observable assertions |
|---|---|---|
| Admission approval instant | B/C | Fake `TimeProvider`: admission before `ApprovedAtUtc` denied; exact approval instant accepted only when effective interval and UTC month also permit. A structurally valid policy string never substitutes for CEO-controlled approval. |
| Policy identity and organization isolation | B/C | Wrong trusted org, duplicate policy/evidence/approval identity, duplicate month, wrong employee set, ambiguous policy evidence and production-authorized policy fail closed. No auto-renewal or defaults. |
| Request-ID reservation lookup | B/D | `FindByRequestId` rejects empty ID, returns defensive active/terminal tombstones, never returns owner capability, preserves original scope/period/policy/bound/accepted-actual/dispute/incident evidence, and supports post-AsyncLocal stream settlement with no current-month policy. |
| Authorization issuance and consumption | C | Existing `RequestId` is the issuance identity; fake `TimeProvider` tests issue/expiry/consume boundaries, one-time consumption, exact request/reservation/scope match, and consumption persistence before dispatch. No caller-supplied timestamp. |
| Immediate dispatch authorization | C | Only the immediate trusted first-transition return during the current gate invocation can lead to one send. Cached, reconstructed, caller-supplied, replayed and post-failure results each yield zero additional sends; transport is never retried under consumed authorization. |
| Audit event validity | B | Table-driven event-kind checks cover nullable pre-reservation identity, required reservation/policy/incident references, period/currency/scope, lifecycle state transitions, nonnegative amounts, and trusted evidence/timestamps. Audit failure yields no send. |
| Snapshot accounting and copying | B | Snapshot period is explicit; exact four-bucket availability, negative availability, checked overflow, current/carry exclusivity, dispute dedupe, and collection defensive-copy behavior are asserted. Snapshot exposes no capability or mutable authority. |

## R1 deterministic acceptance extensions

| Scenario | Required observable assertions |
|---|---|
| Repeated dispatch marking by original owner | First atomic transition alone returns `AuthorizedFirstDispatch` and `MayTransmit=true`; every repeat returns a disposition with `MayTransmit=false`. |
| Concurrent same-owner dispatch | Deterministic barrier: exactly one first-dispatch result; at most one terminal send. |
| Conflicting dispatch owner | Wrong owner gets `InvalidOwnership`, cannot change state or send. |
| Duplicate after completed call | Already-dispatched result denies; duplicate accounting success never replays terminal transmission. |
| Duplicate after transport failure | Still denies; unresolved exposure remains protected and no resend occurs. |
| Invalid/suspended authorization scope | Wrong reservation/request, expired or unconsumed auth, org/employee suspension each denies dispatch and sends zero. |
| Authorization consumption failure windows | Duplicate consumption, cancellation between consume and dispatch, audit failure after consume and dispatch operational failure all deny send; reservation remains protected unless proven no-send release succeeds. |
| Settlement authority isolation | Request-correlated trusted settlement succeeds without owner handle; cannot send, bind, reauthorize, release an undispatched hold, or accept a caller amount. |
| Conflicting settlement retention | First accepted actual remains byte/value-identical; conflict retained separately; one deduplicated dispute hold, incident and org+employee suspension. Equivalent conflict replay adds no exposure. |
| Rollover with all lifecycle states | Reserved, Dispatched and Unresolved prior-period reservations plus disputes carry once; failed cleanup/recording/stream finalization cannot erase exposure. Settled past expenditure is not carried as outstanding. |
| Missing monthly policy | New reservation denied at exact UTC boundary; prior carry and suspension persist; qualifying settlement of existing dispatched request remains available. |
| Carry greater than new limit | Availability negative, reservation denied, no false over-bound incident. Settlement removes carry and posts actual to original period atomically. |
| Policy set validation | Duplicate policy identity, duplicate org-period, overlapping effective intervals, absent policy, unapproved allocation and unknown/duplicate mapping fail closed. |
| BudgetPeriod edge cases | `default` rejected at each trust boundary; invalid constructor arguments rejected; UTC conversion, equality, exact boundary and `9999-12` nullable exclusive end are deterministic. |
| CEO approval provenance | An arbitrary approver string/config field cannot establish approval; synthetic policy cannot become production-authorized; no spend-enabled defaults. |
| Test discovery | Add budget tests only under `tests/AgentEvaluationTests/Financial/`; assert discovered and executed test names/counts, with no `Budget/**` inclusion changes. |

The strategy is a proposed test plan, not evidence that any budget behavior currently exists or has passed.