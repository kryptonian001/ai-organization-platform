# FIN-PRICING-002D - Limitations and Handoff

## Preserved predecessor limitations

The FIN-PRICING-002C acceptance remains authoritative: eight partial META requirements remain unresolved and are not converted to passes here:

| Requirement | Limitation retained |
|---|---|
| META-024 | SDK collapses absent and explicitly null usage. |
| META-035 | Malformed numeric evidence is unavailable to the tracker. |
| META-036 | Nonintegral numeric evidence is unavailable to the tracker. |
| META-041 | Cache-write field absence was verified only synthetically. |
| META-042 | Cache-write explicit null was verified only synthetically. |
| META-043 | Cache-write zero was verified only synthetically. |
| META-044 | Positive cache-write usage was verified only synthetically. |
| META-045 | Invalid cache-write usage was verified only synthetically. |

Synthetic cache-write fixtures validate formula behavior only; they do not establish official provider billing fields, observed usage or retention attribution. The integrated OpenAI adapter currently marks cache-write evidence unsupported. Streaming terminal billing completeness remains unavailable. Twelve-hour cache-write pricing remains unauthorized.

## Explicit scope limits

- Partial amount and new estimation algorithms are not implemented; incomplete required evidence yields null total. Estimation remains separate from actual cost.
- No currency conversion, invoice reconciliation, durable persistence, durable exactly-once behavior, distributed lock, monetary reservation or budget enforcement was added.
- Process-local duplicate protection does not survive process loss.
- Organization identity remains null where existing usage context has no organization identity.
- A provider call with incomplete/unsupported billing evidence is retained as unknown/unsupported, not zero.
- Local tests were not run in a network-isolated environment. No live provider requests were made in test execution, and test API spend was $0.00; this does not prove process-wide network isolation.
- Human acceptance of limitations and independent technical review remain pending. Production inference is not authorized.

## Outstanding acceptance evidence

1. The authoritative definitions for FCA-001 through FCA-042 are absent from the accessible task text, issue #115 and repository search. Their individual dispositions are recorded as not assessable in `09-FCA-001-042-TRACEABILITY.md`; final acceptance requires restoring that register.
2. The isolated Linux CI run and artifact evidence were not produced. COST-120's local baseline comparator passed, but the CI isolation component remains partial.
3. COST-107 workflow-specific financial attribution and COST-108 financial attribution through the DelegationService boundary are not independently exercised, as recorded in `08-COST-001-120-TRACEABILITY.md`.

No issue closure, commit, push, merge, production activation or live inference was performed.
