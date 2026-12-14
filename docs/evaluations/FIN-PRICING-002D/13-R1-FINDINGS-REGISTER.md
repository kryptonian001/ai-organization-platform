# FIN-PRICING-002D-R1 - Findings Register

This is a supplemental R1 record. Documents 01-12 are historical evaluation evidence and are intentionally unchanged. The dispositions below cover the 16 findings explicitly listed as mandatory by FIN-PRICING-002D-R1. FCA-SRC-008 and FCA-SRC-009 are not included in that count and remain proposed deferments, not approved deferments.

## Source findings

| Finding | Required disposition | R1 disposition and evidence |
|---|---|---|
| FCA-SRC-001 - Inconsistent billing evidence validation | Remediate | Remediated by consistent validation of statuses, sources, counts, count relationships, optional reasoning evidence, and supported categories in `ActualUsageCostCalculator`. Missing optional reasoning remains permissible; populated reasoning requires support and remains part of output rather than a separate charge. Calculator evidence tests cover contradictory, unsupported, missing, and negative evidence. |
| FCA-SRC-002 - Noncanonical retention identifiers | Remediate | Remediated with exact supported retention identifiers and fail-closed validation; numeric enum parsing, altered casing/whitespace, undefined and unauthorized categories do not authorize billing. Thirty-minute retention remains available only with explicit qualifying evidence and approved pricing; twelve-hour retention remains unauthorized. Missing cache-write evidence is not treated as zero. |
| FCA-SRC-003 - Structural duplicate equivalence defect | Remediate | Remediated by the single `UsageCostRecord.IsFinanciallyEquivalentTo` mechanism, used by recording and aggregation. It compares all financially relevant properties and retention dictionary key/value contents, ignores insertion order, and excludes only `CalculatedAt`. Tests cover independently built dictionaries and concurrent duplicates/conflicts. |
| FCA-SRC-004 - Empty aggregate completeness semantics | Remediate | Remediated: zero selected requests produce `CompleteFinancialExposureKnown == false`; an empty process-local store is not evidence of zero spend. |
| FCA-SRC-005 - Legacy aggregation financial semantics | Remediate | Remediated: the legacy execution-scoped overload validates and normalizes records, keeps calculated/known-zero and estimated subtotals separate, rejects mixed currencies, and never claims complete exposure because it has no authoritative usage population. The context-free `IUsageCostCalculator` now always labels any numeric result `Estimated` and explains that it is not evidence-qualified actual cost. |
| FCA-SRC-006 - Missing monetary category consistency validation | Remediate | Remediated with shared `FinancialUsageCostRecordValidator` invariants for calculated, known-zero, estimated and unpriced records. Category sums must equal the total using checked decimal arithmetic; contradictory or malformed records are normalized as invalid and their amounts are excluded from totals. |
| FCA-SRC-007 - Financial exposure omission after accounting failure | Remediate | Remediated within the process-local recorded-usage population. Aggregation starts from selected usage identities and emits a validated cost or an explicit unresolved record for missing, invalid, mismatched or conflicted financial results. The recorder returns financial records and conflict identities atomically in one snapshot. |

## Proposed deferments - approval remains pending

| Finding | Status | Boundary |
|---|---|---|
| FCA-SRC-008 - Organization-specific attribution unavailable | Proposed deferment only; not approved or resolved | No persistent organization identity or fabricated runtime attribution was added. Existing null attribution remains null. |
| FCA-SRC-009 - Currency-specific filtering absent | Proposed deferment only; not approved or resolved | Subtotals remain separated by currency, but no currency query filter or conversion was added. |

## Test findings

| Finding | Required disposition | R1 disposition and evidence |
|---|---|---|
| FCA-TEST-001 - Changed baseline endpoint assertions | Remediate | Original endpoint identities and assertions are mapped to current replacement behavior in document 15. The endpoint now projects persisted results and unresolved coverage; it does not calculate or persist costs during GET. |
| FCA-TEST-002 - Duplicate tests reuse dictionary references | Remediate | Remediated with independently constructed retention dictionaries in different insertion orders and equivalent records. The same shared equivalence mechanism is exercised by the recorder. |
| FCA-TEST-003 - Financially inconsistent aggregation fixtures | Remediate | Valid fixtures now satisfy category/total invariants; explicit invalid-record tests establish rejection instead of using invalid data in valid accounting cases. |
| FCA-TEST-004 - Aggregation dimensions not independently tested | Remediate | Organization, employee, execution, assignment, provider, reported model and processing tier are each tested independently; half-open time bounds and currency-separated subtotals are also tested. The original combined-filter regression test is retained. |
| FCA-TEST-005 - Financial request identity mismatch coverage | Remediate | Mismatched usage/result identity is rejected; the recorded request remains an unresolved exposure. Tests cover both the aggregation boundary and the application path. |

## Documentation findings

| Finding | Required disposition | R1 disposition and evidence |
|---|---|---|
| FCA-DOC-001 - Missing authoritative FCA definitions | Remediate | This supplement provides the authoritative descriptions and evidence dispositions for the 16 mandatory R1 findings supplied in the assignment. It does not invent definitions for the historical FCA-001 through FCA-042 identifiers, whose register remains unavailable as recorded in document 09. |
| FCA-DOC-002 - Workflow and delegation verification incomplete | Remediate | Synthetic registered-workflow and DelegationService boundary evidence is documented in document 16. |
| FCA-DOC-003 - Historical CI disposition outdated | Update evidence | Current R1 local execution and build evidence is in document 17. Historical reports are preserved; no R1 CI run or network-isolation result is claimed. |
| FCA-DOC-004 - Documentation overstates capabilities | Remediate | Documents 14, 16, 17 and 18 state the recorded-population boundary, provider evidence limitations, process-local behavior, and unverified CI/network-isolation status explicitly. |

## COST traceability delta

The historical COST matrix in document 08 is not rewritten. This table records the R1 disposition changes and preserved limitations:

| COST requirement(s) | R1 disposition | Evidence / limitation |
|---|---|---|
| COST-039, COST-055, COST-061 | PASS WITH LIMITATION remains | Synthetic cache-write arithmetic and 30-minute retention evidence do not establish official provider billing behavior. |
| COST-077 | DEFERRED remains | No partial-cost or new estimation algorithm was added. |
| COST-079 through COST-083 | PASS, strengthened | Structural equivalence, independent dictionaries, order-insensitive comparison, concurrent duplicates and observable conflicts. |
| COST-084 through COST-090 | PASS, strengthened | Original combined-filter regression identity retained; each supported dimension also tested independently. |
| COST-091 through COST-100 | PASS, with coverage semantics strengthened | Currency/time behavior, empty and known-zero semantics, unresolved exposure and estimate separation are exercised. Completeness requires a nonempty authoritative usage population. |
| COST-107 and COST-108 | PASS for tested synthetic application boundaries | Registered workflow and DelegationService attribution tests are in document 16. This is not provider invoice reconciliation. |
| COST-120 | PARTIAL remains | Local CTRF identity comparison passed, but the Python comparator itself and isolated CI/network-namespace workflow were not run in this Windows session. |

## Acceptance boundary

The mandatory R1 findings above have implementation and deterministic test evidence. This does not constitute human approval of either proposed deferment. It also does not establish provider invoice reconciliation, unrecorded-request coverage, coverage across restarts or instances, distributed exactly-once behavior, or official cache-write behavior. The historical FCA-001 through FCA-042 register and isolated CI evidence remain distinct outstanding acceptance inputs.
