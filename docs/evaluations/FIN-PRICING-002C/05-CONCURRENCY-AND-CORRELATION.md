# FIN-PRICING-002C - Concurrency and Correlation

## Request isolation

Internal request identities are generated per invocation. `UsageExecutionContext` remains `AsyncLocal` and `ProviderRequestAuthorizationContext` remains request-scoped `AsyncLocal`. Provider response metadata is stored in the authorization state and not a shared map.

## Existing deterministic coverage

`BillingMetadataConcurrencyTests` covers same-client overlap, keyed employee overlap, out-of-order response construction, interleaved streaming updates, and concurrent success/failure. `BillingMetadataApplicationAcceptanceTests` covers role clients and real MAF tool-loop requests. Existing cancellation tests use `SyntheticRequestCheckpoint` and bounded cancellation tokens rather than arbitrary delays.

## Evidence assertions

The actual `InMemoryUsageRecorder` assertions verify distinct request IDs, employee attribution, token values, status, execution scope, and assignment scope. Streaming tests verify exactly one record and ambiguous usage for repeated reports. Application tests verify reasoning and unsupported cache-write evidence.

## Cleanup

Authorization scopes and usage execution scopes remain disposables. Streaming enumerators are disposed in `finally`. Test checkpoints support cancellation and release; cleanup can release blocked reads.

## Remaining verification

A fully overlapping real-MAF tool-loop plus independent employee request with controlled transport checkpoints remains deferred. The repository has a real MAF tool-loop test and independent overlapping application tests, but no single new deterministic test combines them through controlled transport checkpoints.
