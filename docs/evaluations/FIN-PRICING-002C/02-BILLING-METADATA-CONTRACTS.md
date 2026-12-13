# FIN-PRICING-002C - Billing Metadata Contracts

## Ownership

Provider-independent evidence is owned by `Organization.Contracts.Usage`. The usage recorder remains application infrastructure-compatible. AI and runtime projects perform extraction and propagation only.

## Core contract

`TokenUsageRecord` preserves the existing positional constructor and financial consumers. Added fields are:

- `EmployeeIdentity`, defaulted to `AgentName`
- `ReasoningTokens`
- `CacheWriteTokens`
- `CacheWriteRetentionTokens`, copied at initialization and exposed read-only
- `ProviderRequestId`
- `ProviderCompletionId`
- `MetadataEvidence`

## Identity semantics

`RequestId` remains the authoritative internal correlation identifier. `ExecutionId` and `AssignmentId` remain nullable. `AgentName`/`EmployeeIdentity` remain employee attribution. `RequestedModel` and `RequestedProcessingTier` are independent from `ActualModel` and `ActualProcessingTier`. The provider completion ID is never substituted for the provider request ID.

## Usage semantics

Nullable token fields remain unknown rather than zero. Explicit zero is represented by a value of zero plus available evidence. Negative, malformed, overflow, and nonintegral values are invalid where observable. Cached input is a subset of input. Reasoning is a subset of output where provider semantics establish that relation. No cache-write or retention values are inferred.

## Evidence

`BillingEvidenceStatus` distinguishes available, missing, explicit null, invalid, inconsistent, unsupported, ambiguous, and unavailable evidence. `BillingEvidenceSource` identifies native SDK, MEAI, verified raw response, response header, or unavailable source. `BillingMetadataEvidence` separately records streaming terminal uncertainty and whether usage was observed.

R2 maps `StreamCompletedSuccessfully` to null for non-streaming requests, true for completed streams, and false for failed, cancelled or incomplete streams, including disposal failure. This observable outcome is independent of usage validity. `StreamingTerminalStatus` remains `Unavailable` for streaming and non-streaming requests; it does not assert provider billing completeness. `ProviderFinishObserved` remains unknown.

## Immutability

Retention evidence is copied at initialization into a read-only dictionary; its values are immutable records. `BillingMetadataImmutabilityTests.R1_IMM_RetentionEvidenceIsAnImmutableSnapshotAcrossRecordCopies` tests source replacement and clearing, attempted mutation through `IDictionary`, record copies, and the existing positional constructor. No SDK object, HTTP response, or raw stream is retained by this contract.

## Transmission evidence

The record does not establish whether the terminal transport was invoked or the provider received a request. Missing headers or request IDs do not establish non-transmission; missing usage does not establish zero financial exposure.
