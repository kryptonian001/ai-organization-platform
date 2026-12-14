# Deterministic evaluation strategy for FIN-BUDGET-001B–001E

All future tests are synthetic and deterministic. No provider API calls or credentials are needed. Preserve the 1,146 currently passing test identities exactly; add assertions rather than replace/rename. xUnit v3 4.0.4 is installed; use `TestContext.Current.CancellationToken` where supported. Concurrency tests use `Barrier`, `CountdownEvent`, `ManualResetEventSlim`, `TaskCompletionSource` with `RunContinuationsAsynchronously`, or controlled schedules—never arbitrary sleeps.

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

The strategy is a proposed test plan, not evidence that any budget behavior currently exists or has passed.