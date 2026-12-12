# 2. Metadata Propagation Matrix

| Metadata | Native SDK | IChatClient | Application contract | Status |
|---|---|---|---|---|
| Input/output/total | Present in synthetic response | Present in UsageDetails | Recorded or unknown as applicable | Verified |
| Cached-read | Present in prompt details | CachedInputTokenCount | TokenUsageRecord.CachedInputTokens | Verified |
| Reasoning | Present in completion details | ReasoningTokenCount | Evaluated at adapter boundary | Verified, not persisted |
| Cache-write | Raw synthetic extension only | No typed/AdditionalCounts key | Not implemented | Unsupported |
| Model | Returned model or missing/null | ChatResponse.ModelId | ActualModel | Verified exact observation |
| Processing tier | Returned service tier or missing | Custom AdditionalProperty | ActualProcessingTier | Verified exact observation |
| Request ID | x-request-id header | Not top-level | Internal application GUID distinct | Partially verified |
| Streaming usage | Independent terminal usage | UsageContent | Completed/incomplete/cancelled records | Verified |
| Streaming request ID | Header transport only | Unverified across updates | Internal GUID only | Deferred |
