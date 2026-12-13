# FIN-PRICING-002C - Metadata Propagation

## Non-streaming lifecycle

`UsageTrackingChatClient` creates the internal GUID, captures execution/assignment context, creates the authorized scope, invokes the existing provider path once, extracts usage/model/tier, reads provider metadata from the request-scoped context, and records exactly one usage record in the existing recorder. Provider exceptions and cancellation remain primary. Recorder failures do not replace provider/cancellation failures.

## Streaming lifecycle

The streaming decorator creates one request identity, advances the existing enumerator under the authorization scope, observes usage reports and model/tier properties, aggregates usage through the existing accumulator, disposes the enumerator in `finally`, and records exactly one record. R2 maps the final status after disposal to `StreamCompletedSuccessfully`: true for completed streams and false for failed, cancelled or incomplete streams. Non-streaming values are null. Provider terminal billing completeness remains `Unavailable` independently of that outcome and of usage validity.

## Usage aggregation

`SingleReportOnly` retains a single report; repeated reports mark usage ambiguous. The existing incremental/cumulative policies remain unchanged for compatibility. Conflicting repeated reports are never summed by the default usage-tracking path.

## Failure and cancellation

Missing usage remains null/unknown. Cancellation remains `Cancelled`. Provider failure remains `Failed`. The runtime record does not capture authoritative transmission state: a synthetic send count only describes a test, and missing response headers or a provider request ID do not prove non-transmission. Terminal invocation alone does not prove provider receipt. Failure or cancellation without usage has unknown exposure. Early disposal leaves the status incomplete; resources are disposed in `finally`.

## Exactly-once scope

The implementation records once in each non-streaming `finally` and once in each streaming `finally`. It does not durably guarantee exactly once after process crashes or recorder persistence loss; no durable queue or transaction was added.

## Provider IDs

Non-streaming and streaming authorized application responses can carry `x-request-id` through the existing response gate and `IProviderResponseMetadataContext`. Direct synthetic clients outside the gate do not create provider-header evidence. Completion IDs are captured separately from native non-streaming `ChatCompletion.Id` where available.
