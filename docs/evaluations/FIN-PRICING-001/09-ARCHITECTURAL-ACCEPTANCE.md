# FIN-PRICING-001 — Architectural Acceptance

**Repository:** `kryptonian001/ai-organization-platform`  
**Tracking issue:** #107  
**Predecessor successor:** FIN-PRICING-002A  
**Assessment date:** 2026-12-12

## Owner approval evidence

The owner approved D01-D14 for FIN-PRICING-001/FIN-PRICING-002A evaluation and set the following authorized policies:

| Decision | Owner-approved policy |
|---|---|
| D01 | Model is `gpt-6-luna`; provider is OpenAI |
| D02 | Authorized execution tier is Standard only |
| D03 | Currency is USD and pricing unit is one million tokens |
| D04 | Short context includes exactly 272,000 input tokens; long context begins at 272,001 |
| D05 | Short Standard rates: ordinary $0.10, cached $0.01, 30m write $0.125, output $0.50 |
| D06 | Long Standard rates: ordinary $0.20, cached $0.02, 30m write $0.25, output $0.75 |
| D07 | Cache writes replace ordinary input charges for affected tokens; reasoning is included in output |
| D08 | 12-hour cache retention is not authorized; global processing only |
| D09 | Fast is informational/estimation only; Flex and Batch are deferred |
| D10 | Pre-request estimates use the highest authorized long-context rates and remain estimates |
| D11 | Missing billing metadata remains Unknown/Pending Reconciliation; failed/cancelled requests remain unknown unless zero is established |
| D12 | Pricing snapshots must be immutable and stored monetary precision must support at least 12 decimal places |
| D13 | Provider request-ID capture and custom provider metadata extraction are authorized for deterministic evaluation |
| D14 | Production inference remains blocked; no monetary reservation implementation or API migration is authorized |

## Architectural review findings

| Finding | Required correction | Applied correction |
|---|---|---|
| FPRC-001 Context boundary | Short context is exactly 272,000; long starts at 272,001 | Updated predecessor pricing, boundary and implementation documents to remove exclusive/overlap ambiguity |
| FPRC-002 Estimation policy | Long 30m estimate: 16,384 * 0.25/1M + 2,048 * 0.75/1M = $0.005632; no 12h use | Updated the financial specification with $0.004096 input, $0.001536 output and $0.005632 total |
| FPRC-003 Missing metadata | Missing cache-write data cannot become zero or ordinary input; unknown remains unknown | Updated missing-usage policy and catalog/impact language; a conservative reservation may be retained separately |
| FPRC-004 SDK propagation | Distinguish native SDK availability from verified end-to-end adapter propagation | Added FIN-PRICING-002A status and its synthetic evaluation scope to SDK and report documents |
| FPRC-005 Monetary precision | Stored cost precision is at least 12 decimals; no premature intermediate rounding; reservation rounding upward | Updated predecessor precision and rounding recommendations |
| FPRC-006 Existing catalog | Accepted appsettings has ordinary/cached/output but no cache-write field | Updated repository impact assessment to state the existing baseline accurately |

## Corrected predecessor documents

The following FIN-PRICING-001 documents were corrected:

- `01-PROVIDER-PRICING-RESEARCH.md`
- `02-BILLING-SEMANTICS-MATRIX.md`
- `03-SDK-CAPABILITY-ASSESSMENT.md`
- `04-REPOSITORY-IMPACT-ASSESSMENT.md`
- `05-FINANCIAL-CALCULATION-SPECIFICATION.md`
- `06-PROPOSED-PRICING-CATALOG.md`
- `07-IMPLEMENTATION-AND-TEST-PLAN.md`
- `08-EVALUATION-REPORT.md`

No predecessor research was retroactively marked Verified where it remains SDK/API/billing behavior dependent.

## Approved operational policies

- Standard is the only authorized execution tier.
- The 16,384 input estimate and 2,048 output limit remain repository controls, not verified provider ceilings.
- The pre-request estimate is not a verified monetary upper bound.
- No cache 12-hour write, regional processing, Flex, Batch or Fast execution is activated.
- Unknown and Pending Reconciliation data are distinct from Known Zero.
- Provider request IDs may be captured, but no provider request ID is fabricated if the transport does not return it.
- Production inference, pricing activation and monetary reservations remain blocked.

## GitHub tracking disposition

- GitHub issue #107: **Closed by the FIN-PRICING-001/architectural acceptance evidence set**, subject to independent architect review.
- Handoff complete: FIN-PRICING-002A performed deterministic native SDK, IChatClient adapter and application-composition metadata evaluation.
- FIN-PRICING-002A evidence: 42 targeted executions passed; the full suite passed 790 executions; the accepted 748 baseline subset passed.
- GitHub issue #109 remains the successor evaluation record and has no production activation disposition.

## Remaining unresolved billing behavior

- Failed/cancelled/provider-network billing guarantees remain unresolved unless a provider response or invoice establishes zero or a cost.
- Exact provider-effective and historical supersession dates remain unresolved.
- Native Chat Completions cache-write/retention breakdown requires deterministic SDK and adapter observation; it must not be assumed from Responses-only documentation.
- Provider invoice/provider-reported expenditure reconciliation remains outside authenticated scope.
- Actual alias/snapshot remapping and actual provider tier under Fast or project settings remain subject to live provider data and do not activate production inference here.

## Independent acceptance

Independent architectural acceptance remains with the reviewing architect. This document records owner policy and predecessor corrections but does not claim live provider billing reconciliation.
