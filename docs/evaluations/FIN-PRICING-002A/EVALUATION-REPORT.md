# FIN-PRICING-002A — Actual SDK Billing Metadata Evaluation Report

**Repository:** `kryptonian001/ai-organization-platform`  
**Tracking issue:** #109  
**Predecessor:** #107 FIN-PRICING-001  
**Assessment date:** 2026-12-12

## Disposition

**Partial / successful deterministic evaluation.**

The actual OpenAI SDK 2.14.0, M.E.AI.OpenAI 10.11.0 adapter, application composition, streaming accumulator and synthetic terminal were exercised. The accepted baseline and all new deterministic metadata tests pass. Live or authenticated provider inference was not used.

## Resolved package versions

| Component | Resolved version | Result |
|---|---:|---|
| OpenAI | 2.14.0 | Matches predecessor |
| Microsoft.Extensions.AI | 10.11.0 | Matches predecessor |
| Microsoft.Extensions.AI.OpenAI | 10.11.0 | Matches predecessor |
| Microsoft.Extensions.AI.Abstractions | 11.0.1 | Matches predecessor |
| Microsoft Agent Framework | 1.28.0 | Matches predecessor |
| System.ClientModel | 1.15.0 | Matches predecessor |

Evidence: `src/AI.OpenAI/obj/project.assets.json` and project manifests.

## Actual propagation findings

- Native SDK: input, output, total, cached-read and reasoning counts deserialized successfully.
- Native SDK: actual model and default/actual service-tier fields deserialized successfully in synthetic JSON.
- Native SDK: no typed `ChatInputTokenUsageDetails.CacheWriteTokenCount`, `ChatTokenUsage.CacheWriteTokenCount`, or cache-write-details property exists.
- Native SDK: no typed `ChatCompletion.RequestId` property exists; `x-request-id` is transport/header metadata and custom capture is still required.
- Native SDK: `JsonPatch`/raw model extensibility exists, but cache-write fields must be custom-extracted and are not promoted to typed properties.
- IChatClient: input, output, total, cached-read and reasoning counts propagated to `UsageDetails`.
- IChatClient: actual model propagated to `ChatResponse.ModelId` and update `ModelId`.
- IChatClient: actual tier propagated through the repository's custom `Organization.ActualProcessingTier` additional property.
- IChatClient: cache-write counts and retention breakdown did not propagate to `UsageDetails` or `AdditionalCounts`.
- IChatClient: `AdditionalCounts` availability is observed but cache-write values are not present.
- IChatClient: `ChatResponse.RawRepresentation` is a native `OpenAI.Chat.ChatCompletion`; streaming updates retain native raw representation objects.
- Streaming: final usage with input/output/total/cached/reasoning propagated.
- Streaming: missing final usage remains unknown in the adapter path.
- Streaming: multiple usage reports are observed by the synthetic adapter path and must be disambiguated by the application accumulator.
- Cancellation and malformed streaming usage are retained as cancellation/error or unknown metadata, not silently zero.

## Synthetic fixture classification

- `prompt_tokens`, `completion_tokens`, `total_tokens`, `prompt_tokens_details.cached_tokens`, `completion_tokens_details.reasoning_tokens`, `model`, `service_tier`, and streaming usage are documented Chat Completions response fields.
- `prompt_tokens_details.cache_write_tokens` was intentionally supplied as an extension-only Chat synthetic field. It is not promoted by the installed SDK and is not evidence of a typed official SDK property.
- `ttl_30m_tokens` and `ttl_12h_tokens` are not added as Chat native response fields; 12h remains unauthorized and unsupported in this evaluation.
- Unsupported model/tier, negative counts, malformed types and inconsistent totals are synthetic malformed or unsupported test data.

## Test evidence and quality corrections

Weak or tautological assertions were removed after review. Exact evidence is summarized in `TEST-QUALITY-REMEDIATION.md`. Scenario-specific tests now assert exact typed values for absent, zero, negative, inconsistent, unsupported and malformed data. Cancellation tests require `OperationCanceledException`, SDK request-ID tests require the actual `x-request-id` raw response header, cache-write tests require absence of typed SDK properties, and application tests require distinct correlated usage records plus zero terminal sends for cancelled/unauthorized calls.

| Suite | Executed | Passed | Failed | Skipped |
|---|---:|---:|---:|---:|
| Billing metadata target | 44 | 44 | 0 | 0 |
| Full deterministic suite | 792 | 792 | 0 | 0 |
| Accepted baseline subset | 748 | 748 | 0 | 0 |

The 792 result above is the previous CI execution, which passed the tests but failed the regression comparator because two baseline test methods were renamed. Their original identities have since been restored. A fresh local synthetic metadata run passed 44/44; the repository comparator passed when those 44 results were combined with the previous CI run's 748 non-metadata results and compared to the original 790-test baseline. This mixed-run comparison is not a fresh full-suite or CI run. Passing counts alone do not establish the metadata architecture; see the remediation document for unverified scenarios and assertion limits.

## Build evidence

- `dotnet restore src/AIOrganizationPlatform.slnx`: passed.
- `dotnet build src/AIOrganizationPlatform.slnx --no-restore`: passed, 0 warnings, 0 errors.
- External provider inference requests: 0.
- External provider API expenditure: $0.00.
- Production provider calls were prevented or replaced by synthetic terminal handlers.

## Financial result

- Complete reference usage 10,000 input, 4,000 cached read, 2,000 cache write, 1,000 output has ordinary input 4,000 and calculated Standard short-context cost $0.00119.
- This is a test-only reference calculation. No production calculator or pricing configuration was modified.
- Missing cache-write metadata remains Unknown/Pending Reconciliation; no test converts it to zero or ordinary input.
- Failed/cancelled/provider-missing usage remains unknown or cancellation status, not known zero.

## Outstanding implementation blockers

- Request-ID capture requires an explicit pipeline/header adapter.
- Cache-write and 30m/12h breakdown requires provider/custom metadata implementation.
- Reasoning count is native and propagated, but the repository usage contract currently omits it.
- Provider-reported expenditure remains unavailable through SDK usage metadata.
- Live alias/snapshot, historical effective date and invoice reconciliation remain unresolved and require authenticated/provider-billing evidence if later approved.
