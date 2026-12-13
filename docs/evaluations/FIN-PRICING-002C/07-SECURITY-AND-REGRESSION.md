# FIN-PRICING-002C - Security and Regression

## Baseline

- Original accepted baseline: 895 executions, 895 passing, 0 failed, 0 skipped.
- Original implementation reported 895 passed, 0 failed, 0 skipped.
- No baseline test was deleted or renamed in R1.
- The repository CTRF comparator found no missing baseline passing instances; all five comparator unit tests passed.
- The FIN-PRICING-002A-R2 individual META-001 through META-080 inventory and R2-006 security mapping remain in `docs/evaluations/FIN-PRICING-002A/09-R2-REMEDIATION-REPORT.md`. Those predecessor identifiers are not interchangeable with the FIN-PRICING-002C matrix in document 06. The full predecessor test executions were preserved by the comparator; historical dispositions are not silently upgraded.

## Build

- Original implementation evidence reported a successful restore and a 34-warning baseline clean build.
- Equivalent Debug clean builds on the same SDK: accepted predecessor and R1 each had 34 warnings and 0 errors. Normalized diagnostic comparison found the same warnings; `xUnit1051` in `tests/AgentEvaluationTests/Financial/PricingMetadata/OpenAIStreamingBillingMetadataTests.cs` shifted from line 288 to line 291 due to three earlier assertions, not a new warning. The historical 33-to-34 diagnostic remains unidentified.
- No dependency upgrade or analyzer rule change.

## R1 regression

The local full suite passed 953 executions, with 0 failed and 0 skipped; the accepted predecessor passed 895. The repository Python comparator, run with session-local Python 3.13.11, reported no missing baseline passing instances; its five unit tests passed. Neither suite run was network-isolated; isolated CI remains pending.

## Security

Unauthorized model and gateway failures remain blocked before terminal transport. No alternate provider client or metadata retrieval request was introduced. Existing authorization lifetime, single-use consumption, endpoint restrictions, input/output limits, retry-zero policy, envelope validation, bounded buffering, cancellation, estimated-input interlock, and pricing snapshot validation remain active.

## Pricing

Production checked-in pricing and the strict synthetic pricing validator remain registered and active. No cost calculation or monetary reservation was implemented.

## Network and expenditure

The historical report stated zero external provider requests and $0.00 expenditure. No live provider requests were intentionally made in R1, but the local full run was not network-isolated and external traffic and expenditure were not independently measured. Network-isolated CI remains pending after an authorized commit and push.
