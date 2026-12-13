# FIN-PRICING-002C-R2 remediation report

## Finding and correction

BPM-CLOSE-001 (medium): `CreateMetadataEvidence` assigned null to `StreamCompletedSuccessfully` for every stream and true to non-streaming requests, conflating observable application completion with provider terminal billing evidence. Non-streaming terminal evidence was also marked available despite not being applicable.

`UsageTrackingChatClient.RecordUsage` now passes the existing final `UsageExecutionStatus` into `CreateMetadataEvidence`. That method maps completed streams to true, failed/cancelled/incomplete streams to false, and non-streaming requests to null for every usage path. It assigns `StreamingTerminalStatus.Unavailable` in all paths. `ProviderFinishObserved` is unchanged. The existing streaming `finally` handles disposal before recording; disposal failure therefore records failed/cancelled rather than successful completion. No public contract, aggregation policy, provider gate, request ID behavior or recorder exception handling was changed.

## Changed files

- `src/Agents.Runtime/Middleware/UsageTrackingChatClient.cs`: status mapping and unavailable terminal evidence.
- `tests/AgentEvaluationTests/Financial/PricingMetadata/BillingMetadataStreamCompletionTests.cs`: deterministic non-streaming, usage-variant, disposal-failure and recorder-failure tests.
- `tests/AgentEvaluationTests/Financial/PricingMetadata/BillingMetadataConcurrencyTests.cs`: actual-recorder completion assertions in controlled overlapping streams.
- `02-BILLING-METADATA-CONTRACTS.md`, `04-METADATA-PROPAGATION.md`, `06-DETERMINISTIC-TEST-RESULTS.md`, `08-METADATA-LIMITATIONS.md`, `09-IMPLEMENTATION-HANDOFF.md`, `10-EVALUATION-REPORT.md` and this report: R2 semantics, mappings, handoff and results. Historical R1 report 11 is unchanged.

## Deterministic test mapping

All listed scenarios passed. The R2 test class uses the actual tracking decorator and actual in-memory recorder except the explicit recorder-failure cases, which assert the single attempted record. The concurrency tests use actual application composition and synthetic HTTP transport.

| Test ID | Evidence |
|---|---|
| BPM-R2-001 | `R2_NonStreamingCompletionIsNotApplicable`, completed |
| BPM-R2-002 | `R2_NonStreamingCompletionIsNotApplicable`, failed |
| BPM-R2-003 | `R2_NonStreamingCompletionIsNotApplicable`, cancelled |
| BPM-R2-004 | `R2_CompletedStreamIsIndependentOfUsageValidity`, valid; `R1_InterleavedStreamsRecordIndependentBillingEvidence` |
| BPM-R2-005 | `R2_CompletedStreamIsIndependentOfUsageValidity`, missing |
| BPM-R2-006 | `R2_CompletedStreamIsIndependentOfUsageValidity`, ambiguous; concurrent ambiguous variant |
| BPM-R2-007 | `R2_CompletedStreamIsIndependentOfUsageValidity`, invalid |
| BPM-R2-008 | `R2_CompletedStreamIsIndependentOfUsageValidity`, inconsistent |
| BPM-R2-009 | `R1_ConcurrentStreamingVariantsDoNotContaminateValidStream`, cancel |
| BPM-R2-010 | `R1_ConcurrentStreamingVariantsDoNotContaminateValidStream`, fail |
| BPM-R2-011 | `R1_ConcurrentStreamingVariantsDoNotContaminateValidStream`, dispose |
| BPM-R2-012 | `R2_DisposalFailureAfterEnumerationRecordsFailure` |
| BPM-R2-013 | `R2_CompletedStreamIsIndependentOfUsageValidity`, all cases assert unavailable terminal status |
| BPM-R2-014 | `R1_InterleavedStreamsRecordIndependentBillingEvidence`; `R1_ConcurrentStreamingVariantsDoNotContaminateValidStream` |
| BPM-R2-015 | `R2_RecorderFailurePreservesPrimaryFailureAndEvidence`, cancellation false, both modes |
| BPM-R2-016 | `R2_RecorderFailurePreservesPrimaryFailureAndEvidence`, cancellation true, both modes |

## Regression and security

- Reviewed starting branch and HEAD: `feature/FIN-PRICING-002C`, `0e1595bad1bccd5bcbf2a20411893e236a0d336c`; initial worktree clean. GitHub run `49041278454` reports success on that commit. It is baseline CI, not R2 CI.
- Restore succeeded. On .NET SDK 11.0.101, equivalent local clean builds before and after the change each produced 34 warnings and zero errors; all 34 unique warning diagnostics matched exactly.
- Reviewed baseline: 953 passed, zero failed, zero skipped. R2: 966 passed, zero failed, zero skipped, including 13 new executions. Detailed test run and targeted concurrency tests passed.
- The repository comparator reports no missing previously passing baseline instances; its five unit tests passed using a session-local Python runtime.
- Local test runs were not network-isolated: the Linux isolation script could not run in this Windows environment, WSL listed only Docker Desktop, and the Docker Linux engine was unavailable. No live provider request was intentionally made; external traffic and expenditure were not independently measured. Therefore zero external requests and $0.00 expenditure are not independently established for these runs.
- No changes were made to provider authorization, gate, pricing, rates, request ID extraction, streaming aggregation, production activation or dependencies. Existing security and pricing tests passed as part of the full suite. Synthetic request count assertions and strict mock call counts verify no extra provider requests in the targeted scenarios, not process-wide network isolation.

## Financial handoff and limitations

`HasCompleteTokenCounts` indicates presence only, not validity. Downstream actual-cost computation must separately assess evidence; invalid, inconsistent, ambiguous, missing or unsupported required evidence is not verified actual cost. Approved pricing categories do not prove observed usage. Completed enumeration is not complete provider billing evidence. `FPC-SRC-002` remains deferred to FIN-PRICING-002D; no actual-cost calculation, reservation or persistence was added.

## Acceptance disposition

| Acceptance | Disposition |
|---|---|
| R2-AC-001 | Passed: all three non-streaming outcomes record null. |
| R2-AC-002 | Passed: completed streams record true. |
| R2-AC-003 | Passed: failed, cancelled and incomplete streams record false. |
| R2-AC-004 | Passed: disposal failure records false after final status is set. |
| R2-AC-005 | Passed: terminal status remains unavailable, including non-streaming. |
| R2-AC-006 | Passed: missing and ambiguous usage do not change completion. |
| R2-AC-007 | Passed: invalid and inconsistent usage do not change completion. |
| R2-AC-008 | Passed: independent completion assertions on controlled overlapping streams. |
| R2-AC-009 | Passed: provider failure and cancellation remain primary when recording fails. |
| R2-AC-010 | Passed: one record/attempt per tested underlying call and baseline tests preserved. |
| R2-AC-011 | Passed: presence, validity and cost constraints documented in handoff. |
| R2-AC-012 | Passed locally: all 953 baseline executions remain passing. |
| R2-AC-013 | Passed locally: all 13 new executions and full suite passed. |
| R2-AC-014 | Passed: official comparator and five comparator unit tests. |
| R2-AC-015 | Passed: exact warning sets identical, 34 each. |
| R2-AC-016 | Unverified process-wide: no live provider call was intentional; local runs were not network-isolated. |
| R2-AC-017 | Unverified: expenditure was not independently measured. |
| R2-AC-018 | Passed: applicable evaluation documents updated. |
| R2-AC-019 | Passed: this report created. |
| R2-AC-020 | Pending: authorized commit/push, independent network-isolated R2 CI and architectural review. |

## Final disposition

The scoped implementation and local deterministic remediation are complete. Independent architectural acceptance is not claimed. R2 isolation, external request/expenditure evidence and independent review remain pending; do not infer them from the successful baseline CI or local synthetic tests.
