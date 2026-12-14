# Remediated contract and invariant verification

## Result

The proposed contract is consolidated in `../05-BUDGET-CONTRACT-SPECIFICATION.md`; lifecycle and provider protocol in `../06-RESERVATION-LIFECYCLE-AND-DISPATCH.md`; trusted policies in `../07-TRUSTED-POLICY-AND-IDENTITY.md`; settlement in `../08-SETTLEMENT-AND-FINANCIAL-INCIDENTS.md`. This document records the cross-document contract checks. It is not implementation acceptance.

| Invariant | Required contract | Documents | R1 status |
|---|---|---|---|
| One transmission authorization | Distinct result; `MayTransmit` true iff first atomic dispatch transition; all repeats deny | 05, 06, 10 | Specified; runtime pending |
| Consumption prerequisite | Store-maintained successful consumption tied to reservation/request/auth and expiry; audit alone insufficient | 05, 06 | Specified; runtime pending |
| No capability transfer | Owner capability scoped to reserve/dispatch/confirmed release; no settlement handle | 05, 06, 08 | Specified; runtime pending |
| Settlement correlation | Internal service uses request ID to locate reservation and original usage; validates all identity/provenance; no caller amount | 05, 06, 08 | Specified; runtime pending |
| Streaming scope safety | AsyncLocal authorization is not assumed to survive initial stream enumeration; finalization does not require owner handle | 06, 08, 09 | Specified from inspected lifecycle; runtime pending |
| Accepted actual preservation | First accepted actual remains immutable; conflicts append evidence and protect exposure separately | 04, 05, 08 | Specified; runtime pending |
| Four exclusive buckets | SettledAmount, CurrentOutstanding, PriorPeriodCarry, DisputeExposure; each exposure appears in one authorization bucket | 04, 05, 08 | Specified; arithmetic tests pending |
| Rollover | Carry all applicable outstanding/disputed exposure; preserve original period; no cleanup/stream/failure escape | 03, 04, 05, 08, 10 | Specified; runtime pending |
| Monthly policy availability | Finite approved immutable month policies; no auto-renewal; missing policy denies new admission only | 03, 05, 07, 10 | Specified; runtime pending |
| Negative availability cause | Carry above new limit denies admission without misclassifying as provider over-bound incident | 04, 05, 08 | Specified; runtime pending |
| CEO approval | Human-controlled configuration/change authority; arbitrary string cannot establish approval; allocation remains unapproved | 03, 05, 07 | Specified; actual approval absent |
| Policy provenance | Reservation retains independent budget and monetary-bound provenance and immutable calculation context | 05, 07 | Specified; runtime pending |
| Correlation separation | Pre-dispatch request identity immutable; observations and actual financial evidence stored separately | 05, 08 | Specified; runtime pending |
| Employee cardinality | One agent key per unique employee for initial four agents; exact allocation matching | 05, 07 | Specified; runtime pending |
| Audit identity | Rejection may have no reservation ID; no synthetic GUID; per-event identity rules | 05 | Specified; runtime pending |
| Period totality | Default invalid; UTC conversion; exact boundaries; 9999-12 no overflow | 05 | Specified; compile/tests pending |
| Test discovery | Tests under included Financial directory; preserve project exclusions and assert all new tests execute | 05, 09, 10 | Specified; no tests added |
| Production restriction | Synthetic-only; provider expenditure zero; no production inference activation | 03, 07, 11 | Binding; no activation |

## Explicit non-claims

No durable/cross-instance authority is introduced. No external provider call or production inference is authorized. No real budget allocation, complete provider billing coverage, or verified real-provider token upper bound is established. Compiling proposed snippets cannot prove race safety, store behavior, provider gate integration, or settlement correctness.