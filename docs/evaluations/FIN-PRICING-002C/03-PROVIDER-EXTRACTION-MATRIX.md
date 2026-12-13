# FIN-PRICING-002C - Provider Extraction Matrix

| Field | Native SDK | MEAI | Raw/header | Streaming | Verified method | Limitation |
|---|---|---|---|---|---|---|
| Input | Available | Available | Available | Available | `UsageDetails.InputTokenCount`; `OpenAIChatClientBillingMetadataTests.META_012_013_014_015_016_018_019_020_EndToEndAdapterPropagation`; `OpenAIStreamingBillingMetadataTests.META_041_through_045_FinalStreamingUsagePropagatesNativeFields` | Synthetic usage |
| Output | Available | Available | Available | Available | Same adapter and streaming tests as input | Synthetic usage |
| Total | Available | Available | Available | Available | Same adapter and streaming tests as input | Synthetic usage |
| Cached input | Available | Available | Available | Available | `InputTokenDetails.CachedTokenCount`; same adapter and streaming tests as input | Synthetic usage |
| Reasoning | Available | Available | Available | Available | `OutputTokenDetails.ReasoningTokenCount`; same adapter and streaming tests as input | No double-counting; subset of output |
| Reported model | Available | Available | Available | Available in updates | `ChatCompletion.Model` / `ChatResponseUpdate.ModelId`; `BillingMetadataEvidenceTests.R1_RequestedAndReportedIdentitiesRemainIndependent` | Missing remains null |
| Reported tier | Available | Available through additional property | Available native raw type | Available in updates | `ChatCompletion.ServiceTier`; `OpenAIChatClientBillingMetadataTests.R2_005_IdentityIsObservedNotInferred` | Unsupported tier remains `Unsupported:*` |
| Cache write | Unsupported typed | Unsupported | Synthetic fixture only | Not verified | `BillingMetadataEvidenceTests.R1_ExplicitZerosAreAvailableAndMissingValuesStayUnknown` asserts unsupported | Official schema not established |
| Cache retention | Unsupported typed | Unsupported | Synthetic fixture only | Not verified | `BillingMetadataImmutabilityTests.R1_IMM_RetentionEvidenceIsAnImmutableSnapshotAcrossRecordCopies` tests contract only | 30-minute pricing is approved, but actual usage and retention are unknown; 12-hour pricing remains unauthorized |
| Provider request ID | No typed property | Not propagated by MEAI | `x-request-id` | Verified through the application gate and recorder | `BillingMetadataApplicationAcceptanceTests.R1_ID_StreamingHeaderReachesActualRecorder`; `BillingMetadataConcurrencyTests.R1_ConcurrentStreamingVariantsDoNotContaminateValidStream` | `OpenAIChatClientBillingMetadataTests.R1_DirectAdapterWithoutHeaderDoesNotFabricateProviderRequestId` confirms headerless direct adapter behavior |
| Provider completion ID | `ChatCompletion.Id` | Additional property in processing-tier adapter | Native raw type | No verified typed `StreamingChatCompletionUpdate.Id` | `BillingMetadataApplicationAcceptanceTests.R1_NonStreamingMissingHeaderDoesNotUseCompletionId` | Streaming remains unavailable |
| Stream terminal evidence | Partial | Partial | `[DONE]` fixture only | Unverified complete | `OpenAIStreamingBillingMetadataTests.R2_STREAM_001_through_006_IndependentCompletionSignals`; `BillingMetadataConcurrencyTests.R1_InterleavedStreamsRecordIndependentBillingEvidence` | `[DONE]` or finish absence does not prove provider billing completeness |

Evidence is marked unsupported or unavailable where the SDK/adapter cannot establish official semantics. Synthetic cache-write fields are not represented as provider-supported billing evidence.
