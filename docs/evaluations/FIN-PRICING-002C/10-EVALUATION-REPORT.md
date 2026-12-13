# FIN-PRICING-002C - Evaluation Report

## Disposition

Original implementation: implemented with documented limits. R1 has added controlled concurrency evidence and an individual mapping for all 100 requirements; some scenarios and independent verification remain incomplete. Independent architectural acceptance is not claimed.

## Summary

Provider-independent billing evidence was added to `TokenUsageRecord`; native SDK/MEAI usage and identity fields remain request correlated; verified `x-request-id` headers propagate through the existing authorization context; provider completion ID remains separate; invalid, missing, ambiguous, unsupported, and streaming-terminal uncertainty are represented; and no monetary cost calculation was added.

## Changed files

- `src/Organization.Contracts/Usage/TokenUsageRecord.cs`: billing evidence and immutable fields.
- `src/Organization.Contracts/Usage/ProviderUsageMetadata.cs`: provider metadata keys.
- `src/Organization.Application/Interfaces/Security/IProviderResponseMetadataContext.cs`: narrow response metadata port.
- `src/Agents.Runtime/Context/ProviderRequestAuthorizationContext.cs`: request-scoped response metadata storage.
- `src/AI.OpenAI/Transport/OpenAIRequestGateHandler.cs`: verified header capture.
- `src/AI.OpenAI/OpenAIProcessingTierChatClient.cs`: native completion ID and tier propagation.
- `src/Agents.Runtime/Middleware/UsageTrackingChatClient.cs`: evidence validation and record propagation.
- Two existing deterministic test files: stronger provider/evidence assertions.

## R1 changed files

- `src/Organization.Contracts/Usage/TokenUsageRecord.cs`: snapshot and read-only retention dictionary.
- `src/Agents.Runtime/Middleware/UsageTrackingChatClient.cs`: capture response metadata before authorization scope disposal, including failed first advances.
- `tests/AgentEvaluationTests/Financial/PricingMetadata/BillingMetadataApplicationAcceptanceTests.cs`: application streaming ID and registered MAF overlap tests.
- `tests/AgentEvaluationTests/Financial/PricingMetadata/BillingMetadataConcurrencyTests.cs`: controlled out-of-order, cancellation, interleaved streaming and interruption tests.
- `tests/AgentEvaluationTests/Financial/PricingMetadata/BillingMetadataImmutabilityTests.cs`: retention snapshot and record-copy test.
- `tests/AgentEvaluationTests/Financial/PricingMetadata/BillingMetadataEvidenceTests.cs`: evidence validation and exception precedence tests.
- `tests/AgentEvaluationTests/Financial/PricingMetadata/OpenAIStreamingBillingMetadataTests.cs`: streaming evidence and controlled-stream cleanup.
- `tests/AgentEvaluationTests/Financial/PricingMetadata/OpenAIChatClientBillingMetadataTests.cs`: direct headerless adapter request-ID verification.
- `tests/AgentEvaluationTests/Infrastructure/SyntheticOpenAIBillingTransport.cs`: structured fixture marker matching and disposable checkpoint release.
- `tests/AgentEvaluationTests/Infrastructure/SyntheticRequestCheckpointTests.cs`: checkpoint and routing tests.
- `tests/AgentEvaluationTests/Security/ProviderRequestAuthorizationRemediationTests.cs`: nested authorization metadata isolation and reuse test.
- Evaluation documents 01 through 10 and new `11-R1-REMEDIATION-REPORT.md`: corrected statements and R1 evidence.

## Reused components

Existing usage tracker/decorator, accumulators, recorder, execution context, authorization context, OpenAI tier adapter, request gate, transport factory, synthetic transport, fixtures, and pricing validators.

## Verification

The original report recorded 895/895 passing. Equivalent local Debug clean builds of the accepted predecessor and R1 each had 34 warnings and no errors. Local non-network-isolated runs passed 895/895 and 953/953, respectively. The repository Python comparator found no missing baseline passing instances, and its five unit tests passed. No live provider request was intentionally made; the non-isolated run alone does not independently prove zero external traffic. CI and independent review remain pending.

The 30-minute cache-write pricing category is approved, while actual provider cache-write usage and retention remain unknown. Twelve-hour pricing remains unauthorized.

## R2 correction and verification

BPM-CLOSE-001 is corrected in `UsageTrackingChatClient`: final execution status determines observable stream completion after disposal, independently of usage, while provider terminal evidence remains unavailable. `BillingMetadataStreamCompletionTests` and the extended controlled concurrency tests pass. The reviewed R1 baseline was 953/953; R2 passed 966/966 locally, and the official comparator found no missing baseline passing instances. Equivalent clean builds had 34 warnings and zero errors, with identical warning sets. These local runs were not network-isolated; independent R2 CI and review remain pending. See `12-R2-REMEDIATION-REPORT.md` for the scenario mapping.

## Outstanding

Official cache-write support, streaming request-ID typed support, and complete terminal streaming evidence remain unavailable or unverified. Controlled interleaved streaming and the combined registered MAF/independent employee checkpoint test passed. All META requirements are individually mapped, with 91 passed, eight partially verified and one blocked. Network-isolated CI and independent architectural review require commit/push and independent execution.
