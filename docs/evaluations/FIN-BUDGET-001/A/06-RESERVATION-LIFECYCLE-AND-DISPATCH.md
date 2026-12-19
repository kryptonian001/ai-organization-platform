# Reservation lifecycle, dispatch permission and settlement authority

## Separate authority surfaces

- **Reservation owner capability:** minted by the store only on first reservation creation; authorizes owner-scoped binding, dispatch attempt and confirmed pre-dispatch release. It is never required or exposed for settlement.
- **Authorization consumption:** active provider authorization is bound to the exact handle and consumed once by the existing authorization context. The store records an immutable, request/handle/expiry-bound consumption state only after that trusted context succeeds.
- **Dispatch permission:** a distinct, one-shot result from the store's atomic first `Reserved → Dispatched` transition. Only `AuthorizedFirstDispatch` has `MayTransmit == true`; every duplicate, invalid or operational disposition is false. An idempotent accounting result is never dispatch permission.
- **Settlement authority:** a separate trusted in-process service locates the reservation and original usage by request ID, validates provenance, calculates actual cost and invokes settlement without a handle. It cannot bind/consume authorization, authorize transmission or release a reservation.

Reservation states: `Reserved` means no possible send yet; `Dispatched` means transmission may have occurred; `Unresolved` means possible exposure lacks qualifying actual settlement; `Settled` retains the accepted actual record/amount; `Released` is terminal, evidence-qualified no-dispatch only. Accepted actual settlement, dispute exposure, incidents and suspension are orthogonal. No terminal reservation is reusable.

The owner handle carries reservation ID, request ID and opaque owner token; it is returned only on first creation and never logged or returned in settlement queries. Use a BCL cryptographic random source for the token. This capability limits accidental authority within the trusted process; it does not defend against malicious in-process code. Duplicate request IDs never receive a handle. Request IDs are unique per provider send and retained as tombstones for process lifetime.

## Authorization-consumption state

The existing `ProviderRequestAuthorizationContext` keeps an `AsyncLocal` state and `TryConsume(Guid)` checks request identity and expiry while consuming once. The proposed flow binds the exact reservation handle in that active context, then consumes it once and returns immutable issuance/expiry/consumption evidence. The trusted budget service persists a successful consumption state against the reservation. A failed outcome does not qualify. Dispatch independently requires matching successful consumption, valid owner, exact request/reservation/auth scope, unexpired dispatch instant, `Reserved` lifecycle and unsuspended organization/employee.

Duplicate consumption, cancellation, mismatch, expired/revoked scope or audit/store failure never permits dispatch. If store recording fails after authorization was consumed, do not send and retain the hold; authorization may remain consumed. Cancellation or suspension between consumption and dispatch denies transmission. Dispatch failure after consumption also denies transmission; release is possible only if the store confirms Reserved state and no terminal send was entered. No distributed atomicity is claimed between the local authorization context, store and provider.

## Transition and dispatch-result matrix

Every account effect below is atomic for organization and employee. Reservation status, accepted settlement, outstanding/carry, dispute protection, incidents and suspension are separate state dimensions. Audit records are immutable and committed with the state change they describe; a rejected pre-reservation request has no reservation ID.

| Current state / operation | Required authority and evidence | Result | Exposure effect | Duplicate/audit/rejection |
|---|---|---|---|---|
| None → reserve | Trusted service; approved monthly policy and bound policy; verified input and enforced limits; complete request correlation | Reserved with new owner handle | Add bound to org/employee `CurrentOutstanding` or `PriorPeriodCarry`, according to original period | Exactly one Created handle. Same request ID returns duplicate/conflict without handle. Audit failure/overflow: no mutation or send. |
| Reserved → authorization consumed | Active auth context; exact bound owner handle; unexpired authorization | Reservation stays Reserved; store consumption state becomes consumed | Hold unchanged | First result recorded. Duplicate, cancellation, mismatch, expiry or audit failure is explicit and cannot authorize dispatch. |
| Reserved → dispatch authorization | Store verifies owner, consumed record, exact auth/request/reservation, unexpired dispatch, no suspension, no prior dispatch; atomically commits state and audit | **Only `AuthorizedFirstDispatch` yields `MayTransmit=true`** | Hold unchanged; lifecycle becomes Dispatched | All other dispositions have `MayTransmit=false`: AlreadyDispatched, InvalidReservationState, InvalidOwnership, AuthorizationNotConsumed, AuthorizationMismatch, AuthorizationExpired, SuspendedScope, OperationalFailure. Exactly one linearized first success. |
| Reserved → Released | Original owner; local gate proves terminal `SendAsync` was never entered; no dispatch marker | Released | Remove hold atomically from org/employee current outstanding | Equivalent release is a no-op. Release after dispatch, unknown send status or non-owner is rejected; cleanup failure leaves exposure. |
| Dispatched → Settled | Trusted settlement service; unique original usage; qualifying result from `IActualUsageCostCalculator`; full correlation | Settled; accepted actual evidence retained | Remove ordinary hold/carry; book actual to original period | Equivalent replay is a no-op; no handle required. |
| Dispatched → Unresolved | Missing/unknown/estimated/unsupported/invalid usage, provider error/cancel, incomplete stream/disposal, recorder/calculation failure | Unresolved | Preserve full bound in current outstanding or prior carry | Repeat classification is idempotent; failure is explicit. Never infer zero or no dispatch. |
| Unresolved → Settled | Settlement service later obtains qualifying original usage and immutable pricing evidence | Settled | Apply actual to original period; remove matching carry exactly once | Conflict preserves accepted evidence and creates one deduplicated dispute exposure/incident; no handle required. |
| Settled + conflict | Trusted conflict evaluation detects distinct material authoritative evidence | Lifecycle remains Settled; original accepted actual remains immutable; incident/dispute open | Add reservation-keyed dispute protection once | Equivalent conflict evidence is deduplicated; no repeated hold. |
| Any state + over-bound actual | Complete correlated evidence and actual calculator result | Keep accepted actual; open incident | Record full actual, suspend organization and employee across periods | Never clamp actual or auto-clear. Deduplicate by incident/evidence identity. |
| Released/terminal/non-owner | Dispatch/release/settle with reused handle, wrong request or malformed evidence | Denied | No reduction; a material financial conflict may add protection/suspend | Explicit disposition/audit; never returns dispatch authority. |

`DispatchAuthorizationResult` is distinct from any reservation/accounting result. Its invariant is `MayTransmit == (Disposition == AuthorizedFirstDispatch)`. The gate calls terminal `base.SendAsync` exactly once only when this property is true. Repeated same-owner marking, concurrent calls, a duplicate after a completed provider call, or a duplicate after transport failure must all deny. Concurrent same-owner calls linearize in the store; exactly one may succeed. A crash after commit but before provider invocation retains conservative exposure and cannot retry. Exactly-once external delivery is not claimed.

## Provider gate protocol

1. Retrieve current authorization and validate trusted provider policy and expiry.
2. Snapshot and validate the envelope and exact buffered serialized request using the existing gate and validator.
3. Run existing input assessment; require verified positive `MaximumInputTokens`, never estimated input.
4. Resolve host-trusted organization/employee mapping and execution/assignment correlation.
5. Resolve exactly one explicitly approved monthly budget policy and monetary bound policy, with qualifying billable-coverage evidence.
6. Build `RequestCostBoundInput` only from verified input, enforced serialized output limit, verified attempt maximum and trusted authorization; calculate through the existing `IRequestCostBoundCalculator` and verify matching provenance.
7. Atomically reserve both accounts. Otherwise reject before transport.
8. Revalidate cancellation, authorization expiry and policy; bind handle to authorization state. A pre-dispatch failure can release only with affirmative proof terminal transport was not entered; cleanup failure leaves the hold.
9. Consume authorization for the exact handle/request. Persist successful consumption state and audit before attempting dispatch. Failure/audit error denies send.
10. Check cancellation and suspension, then invoke the atomic first-dispatch operation. Only a true `MayTransmit` advances.
11. Immediately call terminal transport once with the validated buffered body. An exception, timeout or cancellation after dispatch means transmission may have occurred; it never proves non-delivery.
12. Record usage and provider observations with the same request ID. Finalize using the separate settlement service. Missing evidence retains protection.

The successful dispatch transition is the no-dispatch-release boundary. No asynchronous provider, stream or disposal work occurs under the store lock. The store decision immediately precedes terminal send, but the process-to-provider gap is non-atomic and conservatively protected.

## Streaming correlation and settlement

`UsageTrackingChatClient` applies its authorization `AsyncLocal` scope only to the initial streaming `MoveNextAsync()` (`src/Agents.Runtime/Middleware/UsageTrackingChatClient.cs:206-227`), then disposes it before subsequent enumeration. Its finalizer disposes the stream and records usage in `finally` (`:296-350`). `ProviderRequestAuthorizationContext` keeps authorization in an `AsyncLocal` and `TryConsume(Guid)` only checks request ID/expiry then consumes once (`src/Agents.Runtime/Context/ProviderRequestAuthorizationContext.cs:10-42,84-113`). Therefore settlement MUST NOT depend on AsyncLocal provider authorization or a live dispatch handle. The tracker records final usage with original request, execution, assignment and agent identities after stream enumeration/disposal. A trusted settlement service locates the reservation tombstone by host-generated request ID, reads the immutable `IUsageRecorder` record snapshot, and requires exactly one original usage row with matching pre-dispatch identity before recalculating actual cost. Missing or duplicate usage marks exposure unresolved; it never releases the hold. The settlement API returns no owner capability and exposes no transmit, rebind or undispatched-release operation. Only trusted host composition can call it; agents, tools and HTTP callers cannot submit authoritative amounts. Provider observations supplement but never overwrite requested/pre-dispatch identity.

## Failure windows

- Before reservation: reject with no monetary mutation.
- After reservation but before dispatch: release only with confirmed no-send evidence.
- Authorization expiry, cancellation, consumption failure or suspension: no send.
- Authorization consumed but store audit fails: no send; retain hold.
- Dispatch operational failure: `MayTransmit=false`; do not call transport.
- Exception after dispatch commit but before or during send: retain exposure and mark Unresolved; never release.
- Post-send settlement/audit failure: preserve hold and report operational failure; do not hide the primary provider exception.

No network or stream operation runs under the store lock. State transitions linearize under one private lock. The existing provider gate remains the mandatory outbound authorization boundary.