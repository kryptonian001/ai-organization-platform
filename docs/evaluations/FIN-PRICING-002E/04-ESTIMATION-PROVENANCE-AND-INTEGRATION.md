# FIN-PRICING-002E — Estimation provenance and integration

## Financial record and validation

The existing `UsageCostRecord` gained one optional init-only `EstimationMetadata` value, preserving all existing positional constructors. Modern estimates retain the original request/execution/assignment/agent/provider identity; observed and requested model/tier; pricing model/tier; organization and employee identity; immutable snapshot ID, region, currency, billing profile; request and calculation times; provider request/completion IDs; original billing metadata; and copied retention-evidence dictionary.

`FinancialUsageCostRecordValidator.TryValidate` adds structural checks only when modern estimation metadata is present: snapshot/currency/region/time/profile and pricing identity must be explicit, assumptions must be known, coverage must be a priced classification, requested-vs-observed identity assumptions must be coherent, and amount categories must sum. Legacy estimates with no metadata retain their prior structural compatibility. Structural validity is not proof of authorized pricing or arithmetic provenance.

`FinancialUsageCostRecordValidator.IsModernEstimateProvenanceVerified` requires modern metadata, correlates the estimate with original usage identity/evidence, then recalculates via the supplied `IEstimatedUsageCostCalculator` with the recorded calculation time and requires financial equivalence. Tests show an altered but category-summing amount, pricing ID, or assumption cannot pass this verifier. The application must supply the authoritative estimator/catalog; the method does not trust a DTO merely because its fields sum.

`UsageCostRecord.IsFinanciallyEquivalentTo` compares the immutable metadata's value semantics, so a change in assumptions or coverage produces a financial conflict rather than an identical duplicate. Cache-write retention collections continue to be defensively copied by the existing record contract.

## Actual and conservative paths

`ActualUsageCostCalculator` and its accepted formula were not changed. `FinancialUsageCostRecordValidator.MatchesUsage` actual correlation requirements were not weakened. `UsageTrackingChatClient` continues to use only `IActualUsageCostCalculator` and the existing single financial recorder. No estimate replaces an unresolved actual result and no second result is written for the same request identity. The existing `IRequestCostBoundCalculator` registration and implementation are untouched.

## Application composition and no external calls

`Program.cs` registers `IEstimatedUsageCostCalculator` as a singleton `EstimatedUsageCostCalculator`; its dependency is the existing approved `IModelPricingCatalog`. The real application composition test resolves the service, calculates using a synthetic recorded usage, compares the selected pricing ID with the registered catalog resolution, and observes zero outbound provider requests through the test host's blocking handler. No endpoint or runtime automatic estimation was added.

## Aggregation disposition

No aggregator or recorder contract change was necessary for standalone estimation. The existing `EstimatedSubtotal` is a structural subtotal of records with `Estimated` status; it is not labeled or treated here as a provenance-verified subtotal and may include legacy estimated records. The existing development endpoint and runtime still use the actual path. The modern verifier is available for callers that explicitly need to verify an estimate, but integration of a separately identified verified-estimate subtotal is **deferred** to avoid expanding the accepted aggregation/trust boundary. This implementation does not claim that existing aggregate estimate subtotals are provenance-verified. The recorder remains process-local and single-result-per-request; no multiple-type recording behavior was added.
