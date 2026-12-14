# FIN-PRICING-002D-R1 - Financial Coverage and Aggregation

## Evidence-qualified records

`ActualUsageCostCalculator` validates billing evidence before resolving approved pricing or calculating amounts. Required token categories must be available, nonnegative, sourced from a supported evidence source, internally consistent with recorded counts, and related according to the existing billing contract. Optional reasoning evidence may be absent without contradiction; a populated reasoning count must have valid supporting evidence, must not exceed output, and is not billed separately from output tokens.

Retention identifiers are exact contract values rather than permissive enum parses. A positive cache-write amount requires explicit supported retention evidence and authorized pricing. Thirty-minute retention is the only approved retention capability in this scope. Twelve-hour retention remains unauthorized. Pricing availability does not prove that retention occurred, and absent cache-write evidence remains unknown. Synthetic cache-write fixtures establish arithmetic only, not official provider metadata behavior.

## Financial record invariants and equality

`FinancialUsageCostRecordValidator` is the shared boundary for independently constructed records and usage-to-result identity matching. Calculated and known-zero records require explicit pricing/currency context, all supported monetary categories, sufficient billing evidence, and category amounts that sum to the total. Estimates are distinct from actual calculated subtotals. Unpriced statuses cannot carry monetary amounts. Decimal sums are checked for overflow.

`UsageCostRecord.IsFinanciallyEquivalentTo` is the one structural equality rule used for duplicate detection and aggregation. It compares request and organizational identities, provider/model/tier, pricing snapshot and billing profile, region/currency, request time, every monetary category, status, reconciliation state, reason, billing evidence, and retention dictionary contents. Dictionary order is irrelevant. `CalculatedAt` alone is excluded because recalculation time is not financial identity.

## Coverage model

For the coverage-aware aggregate, the selected recorded `TokenUsageRecord` population is authoritative. Each selected usage identity yields exactly one validated corresponding financial result or one explicit unresolved projection. Missing, invalid, identity-mismatched, duplicate or conflicted results remain visible and make completeness false. Known calculated subtotals remain available when other requests are unresolved.

The in-memory financial recorder guards record/conflict state with one lock. `GetFinancialSnapshot` returns both the accepted records and conflicted request identities atomically. The development endpoint reads the usage population and this financial snapshot; it does not invoke a calculator or write a financial record during GET. If a financial result is written after the snapshot, the request is conservatively unresolved for that response.

Example covered by `COST_R1_CoverageIncludesMissingFinancialRequestWithoutDroppingKnownSubtotal`:

| Request | Result |
|---|---|
| A | Calculated: 0.002 USD |
| B | Calculated: 0.003 USD |
| C | No financial result; unresolved |

The aggregate retains 3 unique recorded requests, 2 calculated requests, 1 unknown request, a 0.005 USD known calculated subtotal, and `CompleteFinancialExposureKnown == false`.

Completeness is scoped only to the selected process-local recorded usage population. It does not prove coverage of provider invoices, unrecorded calls, other instances, or activity before a process restart. If raw usage recording itself fails, this mechanism cannot guarantee recovery.

## Legacy compatibility paths

The context-free `IUsageCostCalculator` remains for compatibility and estimation. It now classifies all numeric results as `Estimated` and includes an explicit limitation reason; its amount is not an evidence-qualified actual charge. The legacy `Aggregate(Guid, IEnumerable<UsageCostRecord>)` overload uses shared record validation, never mixes estimated and calculated subtotals, rejects mixed currencies, includes known-zero amounts in its actual subtotal, and always leaves completeness false because it has no authoritative usage population.

Currency conversion, currency query filtering, persistent organization attribution, durable reconciliation, and distributed exactly-once accounting remain out of scope. See document 13 for the R1 finding-by-finding disposition.
