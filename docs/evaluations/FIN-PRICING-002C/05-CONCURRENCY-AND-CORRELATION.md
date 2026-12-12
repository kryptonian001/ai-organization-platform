# FIN-PRICING-002C - Concurrency and Correlation

## Request isolation

Internal request identities are generated per invocation. `UsageExecutionContext` remains `AsyncLocal` and `ProviderRequestAuthorizationContext` remains request-scoped `AsyncLocal`. Provider response metadata is stored in the authorization state and not a shared map.

## Existing deterministic coverage

`BillingMetadataConcurrencyTests.R1_ConcurrentOutOfOrderRequestsRecordIndependentMetadata` blocks both requests, releases B first, checks the actual recorder while A is active, then releases A. `R1_CancellationWhileAnotherRequestIsActiveDoesNotLeakToSubsequentRequest` waits for both requests to enter, cancels A, releases B, and checks a subsequent C. Both use a 15-second cancellation bound and release checkpoints in `finally`. They check independent employee, execution, assignment, internal request and provider metadata through the application recorder.

`BillingMetadataApplicationAcceptanceTests.R1_RegisteredMafToolLoopOverlapsIndependentEmployeeRequest` uses the registered CTO agent and its real organization tool. The synthetic transport confirms one matching tool-result message, blocks the CTO's second request, waits for the SRE request, releases SRE first, then CTO, and checks all three recorder entries and a subsequent context-free request. Both checkpoints are released in `finally` with a 15-second cancellation bound.

`BillingMetadataConcurrencyTests.R1_InterleavedStreamsRecordIndependentBillingEvidence` delivers initial A and B updates, confirms both active, delivers middle A and B updates, completes B and verifies its record while A is active, then completes A. `R1_ConcurrentStreamingVariantsDoNotContaminateValidStream` independently verifies cancellation, provider failure, early disposal, and ambiguous usage for A while B remains active and later completes. Both tests inspect actual recorder entries and verify stream disposal; controlled streams are closed in `finally` and waits use a 15-second cancellation bound.

## Evidence assertions

The actual `InMemoryUsageRecorder` assertions verify distinct request IDs, employee attribution, token values, status, execution scope, and assignment scope. Streaming tests verify exactly one record and ambiguous usage for repeated reports. Application tests verify reasoning and unsupported cache-write evidence.

## Cleanup

Authorization scopes and usage execution scopes remain disposables. Streaming enumerators are disposed in `finally`. R1 tests release checkpoints or close controlled streams in `finally`. `SyntheticRequestCheckpointTests` verifies entry, release, cancellation, bounded waits and rejection of unmatched or ambiguous structured user markers. The transport retains FIFO behavior when no request-specific factory is configured.

## Remaining verification

The new failure variant verifies a failed stream while another stream succeeds. Legacy blocked tests now release their checkpoints or controlled stream on disposal and use bounded waits. `R1_DisposalReleasesWaiterAfterFailedOperation` verifies checkpoint release on a simulated failure, and `R1_TerminalFailureAfterCheckpointReleaseCompletesWithoutBlockedWaiters` exercises failure through the synthetic transport. The individual META matrix is in document 06; partially verified and blocked rows remain explicitly identified.
