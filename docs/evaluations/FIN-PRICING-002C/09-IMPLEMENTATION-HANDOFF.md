# FIN-PRICING-002C - Handoff to FIN-PRICING-002D

## Authoritative contract

Use `TokenUsageRecord` and `BillingMetadataEvidence`. Preserve existing nullable token fields and status semantics. `EmployeeIdentity` is employee attribution. `ProviderRequestId` is header-evidence only. `ProviderCompletionId` is separate native completion identity.

## Cost interpretation

- Null/missing = unknown.
- Zero = known zero.
- Negative/overflow/malformed/nonintegral = invalid.
- Inconsistent = do not reconcile or repair.
- Ambiguous streaming usage = unknown aggregate.
- Unsupported cache-write = unknown, not zero and not ordinary input.
- Cancelled/failed/incomplete with no usage = unknown financial exposure.

`HasCompleteTokenCounts` establishes presence of input, output and total counts only; it does not establish validity. Any actual-cost calculation must independently evaluate billing evidence status. Invalid, inconsistent, ambiguous, missing or unsupported required billing evidence must not be interpreted as verified actual cost. Approved pricing categories do not establish that corresponding usage categories were observed.

## Requested versus reported

Never infer the actual tier/model from the requested value. Unknown, missing, unsupported, or unapproved reported values must remain unknown or unsupported. Fast remains estimation-only.

## Token semantics

Reasoning is not additive to output. Cached input is a subset of input. Cache-write categories must not be inferred or double counted. The 30-minute cache-write pricing category is approved, but actual cache-write usage and retention cannot currently be established through verified provider billing metadata. Missing evidence remains unknown and must not be inferred from the pricing schedule. Twelve-hour cache-write pricing remains unauthorized.

## Streaming

`StreamCompletedSuccessfully` records the observable execution outcome: true for completed streams, false for failed, cancelled or incomplete streams, and null for non-streaming requests. Successful enumeration is not proof of terminal billing completeness. Preserve `StreamingTerminalStatus.Unavailable` unless a verified mechanism establishes terminal evidence. Repeated conflicting usage reports remain ambiguous.

## Deferred legacy finding

`FPC-SRC-002` from predecessor evidence remains a context-free financial consumer finding. FIN-PRICING-002D must not assume context-free records contain sufficient billing identity or validity evidence for actual cost calculation.
