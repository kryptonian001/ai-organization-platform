# Reservation lifecycle, ownership and provider dispatch

## State semantics

`Reserved`: atomic organization+employee hold exists; no possible provider transmission yet. `Dispatched`: gate has crossed its conservative boundary and a send may have occurred; this does not assert provider receipt. `Unresolved`: possible exposure remains but complete qualifying actual amount is unavailable or conflicting. `Settled`: immutable actual amount is accepted by the trusted settlement service (known zero is a Settled reservation with amount 0). `Released`: terminal, evidence-qualified no-dispatch release only. Incident/suspension is an orthogonal classification/account flag, not a second reservation state. `Settled` retains original bound and audit history. There is no transition from a terminal state back to reusable Reserved.

## Ownership and single-use authorization

A successful reserve mints `(ReservationId, OwnerToken, RequestId)` with a cryptographically unpredictable process-local GUID owner token, stored only on the reservation. It is returned only to the creating gate invocation; request ID alone is not authority. Store validates all three values on every lifecycle mutation. Do not return an existing handle on duplicate request. Owner token is never logged. A second concurrent request with the same request ID, even byte-equivalent, receives DuplicateRequest/no handle and cannot dispatch, release, settle or transfer the original hold. A unique request ID is minted per underlying provider send; tool-loop invocations each reserve separately.

Extend `IProviderRequestAuthorizationContext` with one-time `TryBindReservation(requestId, handle)` and handle-aware `TryConsume(requestId, handle)` (proposed). Binding only succeeds in the active scope for the exact request and only once. Consume atomically requires available authorization, unexpired time, same request and exact bound handle. A failed consume revokes the auth; it does not release or return a handle to a caller. The budget service creates/validates ownership; auth context only binds the capability to its own single-use state. A reservation never creates authorization, and successful auth consumption never substitutes for reservation.

Release is permitted only to the owner before the dispatch marker, with affirmative in-process evidence that no terminal `SendAsync` was entered. No caller-supplied assertion or timeout proves no dispatch. Handle possession prevents conflicting duplicates from releasing.

## State-transition matrix

`Org/employee` columns mean the atomic impact on both account views; any failure means neither changes. Every transition appends the specified immutable audit in the same store commit. `Reject` means no monetary decrease; conflicts preserve or strengthen exposure.

| Current | Operation / authority / evidence | Result and balances | Idempotency + audit | Reject/exception |
|---|---|---|---|---|
| none | Create reservation / trusted gate service / unique request, approved trusted policy, verified bound, both availability checks | Reserved; add bound to org and employee outstanding atomically | First call creates one ID/owner token, `ReservationApproved` | Budget exhaustion/policy/identity failure: no hold, `ReservationRejected`; duplicate ID no handle. Overflow/audit failure: no mutation, explicit failure. |
| Reserved | Authorization bind+consume / active gate scope / unexpired authorization, exact handle and request | State unchanged; hold remains | Binding/consumption is one-use; audit `AuthorizationConsumed` or `AuthorizationConsumptionFailed` | Any expiry, cancel, missing/mismatch/previous consumption: no transmission; failure audited; owner may release only after no-send proof. |
| Reserved | Mark dispatch / owning gate / bound auth has just consumed, immediately before terminal send | Dispatched; hold unchanged | Repeated same-owner marker is no monetary change; audit `DispatchMarked` once | Nonowner/wrong request/terminal or released state rejected; mark exception prevents send; if marker commit uncertain, do not send and retain hold. |
| Reserved | Confirmed pre-dispatch rejection / owner / proof transport was never entered | Released; subtract full hold from both accounts atomically | Identical release is no-op; `ReservationReleased` with reason | Post-dispatch or proof absent: reject; store/audit exception leaves hold. |
| Reserved | Cancellation, authorization expiry, policy revalidation failure, input/identity/bound check exception before dispatch / owner / no send occurred | Release only if no dispatch marker and terminal transport not entered; otherwise remain held | `ReservationReleased` or `Unresolved` audit, based on evidence | Cleanup error surfaced/logged; do not allow send. |
| Dispatched | Provider response with qualifying calculated actual / trusted settlement service / original usage correlation and `IActualUsageCostCalculator` result | Settled; remove bound; add full actual to org+employee settled in one commit | Equivalent replay is no-op; `ActualSettlement` | Failed validation/conflicting amount does not remove hold. |
| Dispatched | Complete evidence whose actual total is exactly zero / same authority, status `KnownZero` with all qualifying category/currency/evidence | Settled with 0; release bound and add 0 | Identical duplicate no-op; `KnownZeroSettlement` | Missing/nullable usage is not zero; release rejected. |
| Dispatched | Usage missing/estimated/unsupported/invalid/financial calculation failure | Unresolved; retain entire bound; no settled mutation | Repeated unresolved no-op; `UnresolvedExposure` | Estimated subtotal/recording result cannot release. Explicit error reported; no “success” fallback. |
| Dispatched | Provider failure, cancellation, incomplete stream, early disposal, disposal exception or transport exception | Unresolved; retain full bound because send may have occurred | Duplicate classifying unresolved no-op; audit distinct reason | Never release based on status, absent provider ID, terminal invocation or transport exception. Preserve primary provider exception. |
| Unresolved | Subsequent original usage becomes evidence-qualified actual | Settled; atomically replace hold with full actual in original period | Same evidence replay no-op; `AuthoritativeResolution` | Evidence conflict remains held and suspends; prior resolution is not overwritten. |
| Dispatched/Unresolved | Actual > bound / trusted actual calculator / evidence complete | Settled full actual (no clamp); preserve original bound; incident + suspend org and employee; available may be negative | One incident per reservation/evidence fingerprint; repeats no duplicate money/incident | Overflow/audit failure leaves hold and reports operational error. |
| Settled | Same actual evidence again | Remain Settled; no balance changes | Idempotent success, `DuplicateSettlement` once or deduplicated | Different actual evidence: preserve first settled record, reinstate original bound as unresolved protection, suspend accounts, create conflict incident. |
| Released | Duplicate release | Remain Released; no changes | Idempotent no-op, duplicate audit once | Any dispatch, settlement or reuse attempt rejected; request identity remains consumed. |
| Any terminal or non-owner | Dispatch/release/settle with wrong handle, another request ID, malformed evidence, transferred token | No state/balance changes; on potential financial conflict, suspend and preserve existing exposure | `ConflictingOperation`/`UnauthorizedOperation`; no token logged | Explicit reject; never return a valid handle. |

## Exact `OpenAIRequestGateHandler` protocol

1. Check cancellation; retrieve `ProviderRequestAuthorizationContext.Current`; validate trusted provider policy and expiry.
2. Snapshot headers/options and bounded content exactly as today; validate request envelope, complete serialized body and allowed payload using existing validator.
3. Run existing input assessment on those serialized bytes. Require `IsVerified` and positive verified `MaximumInputTokens`; do not accept `EstimatedInputTokens` or `AllowEstimates`.
4. Resolve trusted organization/employee identity from host config and exact authorized agent key; correlate request, execution, assignment. Reject absent/mismatched context.
5. Resolve exactly one unexpired approved request-cost-bound policy for provider/model/requested tier/USD. Require explicit proof of complete billable-dimension coverage.
6. Construct `RequestCostBoundInput` from gate request ID, exact policy provider/model/tier, verified input maximum, trusted enforced output limit, and verified maximum attempts. Existing retry policy is zero; if there is no evidence for max one transport send, reject. Call `IRequestCostBoundCalculator.Calculate`; require bounded result and verify result request/policy/currency/positive amount independently. A public result object is not proof by itself.
7. Atomically reserve organization and employee capacity; receive unique handle. If not Created, throw provider rejection before transmission.
8. Re-check cancellation and run policy evaluator again. Re-check current auth request and expiry. If any failure, release only using the owner handle and pre-dispatch/no-send evidence; a cleanup failure leaves Reserved exposure and is explicit.
9. Bind the exact handle to the authorization state; then atomically `TryConsume(requestId, handle)`. Record `Consumed` or `ConsumptionFailed` in the store audit under its lock (no balance mutation). If consume fails, do not transmit; release while Reserved if no-send is certain. Authorization consumption cannot be repeated.
10. Check cancellation immediately before dispatch marking. Atomically mark Dispatched with owner handle. This successful commit is the **no-dispatch release boundary**: after it, transmission may happen and release is prohibited.
11. Call the existing terminal `base.SendAsync(validatedRequest, token)` once with the already-buffered, validated bytes. No SDK retries; no alternate transport. An exception from this call is *not* evidence of non-delivery.
12. Preserve response metadata/stream lifecycle. Actual settlement is performed from the original correlated usage via `UsageTrackingChatClient`/trusted settlement service. Successful response alone is not financial evidence. Any missing/estimated/unknown/incomplete/failed usage marks Unresolved; settlement failure leaves hold effective.

### Failure windows

- Before reservation: reject, no mutation.
- Reservation creation fails: no send.
- After reserve but before auth consumption: revalidate, then release only with proof that no send path ran. Cancellation tokens do not flow into required synchronous post-dispatch operations.
- Auth expires or `TryConsume` loses a race after reservation: no send; owner release is allowed only while Reserved. Revoked auth cannot be rebound/replayed.
- Auth consumed but dispatch mark fails: never call transport; retain or owner-release only if store proves still Reserved and no send; no replacement request reuses the handle.
- Exception after dispatch mark but before `base.SendAsync`: conservative Unresolved; never release because control boundary was crossed.
- Transport exception/timeout/cancel: possible delivery; Unresolved. Do not infer failed transmission.
- Post-send settlement/audit exception: keep original reservation/hold; preserve primary provider exception and separately report financial finalization failure.

No network/stream work runs inside the store lock. Store operations have linearization points at one state snapshot publication under one private lock. The exact existing gate remains the last mandatory outbound policy boundary.