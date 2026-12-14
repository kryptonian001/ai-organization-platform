# FIN-PRICING-002E — Security, financial controls, and limitations

## Preserved controls

- Actual cost remains isolated in `IActualUsageCostCalculator`; no actual calculation formula or actual evidence requirement was loosened.
- Modern estimates resolve only through the existing context-aware `IModelPricingCatalog.Resolve` with estimation purpose and immutable snapshots. No legacy `Find` fallback exists.
- Only estimation- or execution-authorized snapshots can resolve; research-only and unauthorized pricing are rejected. Region eligibility, USD, billing profile, effective time, context band, and processing tier are checked.
- Fast estimation-only pricing does not authorize provider execution. Existing provider request policy and production activation restrictions are unchanged.
- Estimates retain `Estimated` status including zero, preserve null/unresolved amounts, disclose assumptions/coverage, and cannot be verified without deterministic recalculation against the applicable catalog and original usage.
- Estimates are not provider-confirmed charges, invoice reconciliation, actual cost, or a conservative maximum. Do not use the estimated subtotal as a reservation or spending limit.
- Existing duplicate usage/financial conflict behavior and actual calculator provenance checks remain in place. The process-local recorder, non-atomic snapshots, and no-durable-accounting limitations remain unchanged.
- No new public endpoint, persistence, currency conversion, monetary reservation, budget enforcement, live inference, pricing schedule, or provider authorization was added.

## Accepted predecessor limitations retained

The eight partially verified FIN-PRICING-002C META requirements remain partial and are not upgraded here:

| Requirement | Preserved limitation |
|---|---|
| META-024 | SDK collapses absent and explicitly null usage. |
| META-035 | Malformed numeric evidence is unavailable to the tracker. |
| META-036 | Nonintegral numeric evidence is unavailable to the tracker. |
| META-041 | Cache-write field absence was verified only synthetically. |
| META-042 | Cache-write explicit null was verified only synthetically. |
| META-043 | Cache-write zero was verified only synthetically. |
| META-044 | Positive cache-write usage was verified only synthetically. |
| META-045 | Invalid cache-write usage was verified only synthetically. |

Synthetic 30-minute cache-write cases validate arithmetic and evidence handling only. They do not prove official provider cache-write schema or actual provider retention attribution. Twelve-hour retention remains unauthorized. Provider streaming terminal billing evidence remains limited. Financial accounting is process-local and usage/financial snapshots are not atomic. Calculated and estimated amounts are not provider-confirmed invoice charges.

## Residual limitations

- `LimitedTokenDerived` results may omit unresolved charge categories; they are neither an upper nor lower bound.
- Existing aggregate `EstimatedSubtotal` remains structural and is not modern-provenance-verified. A separately typed verified-estimate aggregate is deferred.
- Historical approved snapshots must remain available to reproduce estimates; persistence/versioning across deployments is not provided here.
- Independent network-isolated CI was not executed from this Windows environment. This is an acceptance blocker, not a pass.
- Independent architectural verification and human owner acceptance have not occurred. This report does not claim either.
- No independent provider expenditure telemetry was collected. The local synthetic test host observed zero provider requests; no live provider call was made and authorized provider API expenditure is $0.00.
