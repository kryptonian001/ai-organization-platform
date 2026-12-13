# FIN-PRICING-002D - Recording and Aggregation

## Process-local financial recording

`IFinancialUsageRecorder` is implemented by the existing `InMemoryUsageRecorder`, which remains the same singleton instance as `IUsageRecorder` in the application composition. The accounting key is the internal provider-request `RequestId`.

- First submission is `Added`.
- An equivalent submission is `IdenticalDuplicate`; it does not change totals.
- A conflicting submission with the same request ID is `ConflictingDuplicate`; it is not overwritten or counted twice.
- `ConcurrentDictionary.TryAdd` provides process-local concurrent duplicate protection.
- Unknown, invalid, unsupported and unauthorized records are stored even when `TotalCost` is null.

This is explicitly process-local, not durable exactly-once accounting. No database, distributed lock or persistence layer was added.

## Aggregate semantics

`UsageCostAggregationQuery` supports organization, employee, execution, assignment, provider, reported model, processing tier, currency and time filters. Time windows are inclusive-start/exclusive-end. Results deduplicate equivalent request IDs and reject conflicts. Per-currency subtotals are separate; mixed currencies are never combined.

Each aggregate reports total unique requests, calculated/known-zero/unknown/invalid/unsupported/unauthorized/estimated counts, calculated and estimated subtotals by currency, and `CompleteFinancialExposureKnown`. Any unresolved or estimated actual exposure makes complete exposure false. Estimated values are never included in calculated subtotals. Empty and context-free records remain representable; null identities are not synthesized.

Partial monetary amounts are not supported. An unknown record remains visible and cannot disappear from the aggregate merely because its amount is null.
