# FIN-PRICING-002E FIA — Estimate provenance and representation

## Provenance verification

`FinancialUsageCostRecordValidator.IsModernEstimateProvenanceVerified` was inspected and exercised without changing it. It requires an `Estimated` record with modern estimation metadata, a non-default calculation time, matching request/execution/assignment/agent/provider/model/tier/organization/employee/time/region/currency/provider IDs and original billing/retention evidence, structural validity, authoritative recalculation through `IEstimatedUsageCostCalculator`, an estimated recalculation result, and financial equivalence.

The verifier does not trust a category sum alone. Test manipulations include a changed total, categories and total changed coherently, pricing ID/model/tier/region/currency, requested and observed model/tier, assumption flags, unresolved-charge assumption, coverage, request/execution/assignment/employee/organization identities, original billing and retention evidence, removed metadata, and a default timestamp. All fail verification. A valid changed calculation time succeeds because time is not part of financial equivalence; the default timestamp fails. An unpriced or non-estimated replay returns false. An unexpected operational exception propagates instead of being shaped into successful verification.

## Authoritative replay scenarios

`FIA_PROVENANCE_ReplaysEverySupportedEstimationScenario` calculates, validates, verifies, and replays each case against the same authoritative estimator/catalog:

- complete supported token categories;
- no metadata object and an omitted optional evidence item;
- requested-model and requested-tier assumptions;
- unknown cached-input count/evidence;
- missing cache-write usage and explicit unsupported-without-value marker;
- positive cache-write with matching verified evidence;
- failed and cancelled execution;
- incomplete streaming terminal evidence;
- supported zero-valued estimate;
- estimation-only authorized snapshot;
- historical snapshot selection.

Every resulting amount remains `UsageCostStatus.Estimated`; no actual financial completeness is asserted.

## Contract representation

Deterministic JSON serialization and deserialization preserve null cached/cache-write evidence, null `CacheWriteCost`, the visible estimation metadata and assumptions, `Estimated` status, null observed model, and the separately identified pricing model. `UsageCostRecord.IsFinanciallyEquivalentTo` returns true for the round-trip representation. A null organization identity remains null. Cached input without an available evidence item uses the ordinary rate, retains its original recorded count/evidence, and sets `CachedInputPricedAtOrdinaryRate`; no observed zero is fabricated.

A successful monetary zero remains `Estimated`. The evidence-qualified actual calculator remains the only authority for `KnownZero`. Incomplete/failed/cancelled/streaming-limited cases preserve qualified estimate coverage and unresolved exposure.

## Actual and conservative paths

The actual calculator, actual-cost formula, `MatchesUsage` actual correlation rules, runtime accounting, usage recorder, conservative bound implementation, and financial recording trust boundary are unchanged. Runtime tracking still calculates and records through `IActualUsageCostCalculator` only. Estimate provenance is a separate capability; it neither converts an estimate into actual cost nor proves an invoice amount or maximum exposure.
