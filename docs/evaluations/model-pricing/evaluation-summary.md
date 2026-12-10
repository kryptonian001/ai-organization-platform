# FIN-CATALOG-001 — Final Regression Evaluation Summary

**Evaluation date:** 2026-12-05  
**Scope:** Full solution build, configured Microsoft.Testing.Platform discovery and deterministic execution, authoritative pricing-document research, read-only inspection of CAT-DEF-001/002 resolutions, and the final completion determination. This evaluation changed evaluation documentation only; source, tests, dependencies, and application configuration were not changed.

The requested `docs/evaluations/pricing-catalog/` directory and named documents were absent. By best-effort assumption, these updates use the nearest four existing records under `docs/evaluations/model-pricing/`; no duplicate directory or documents were created. Task 6 is completed here. Existing unrelated worktree changes were preserved.

## Final completion determination

**PARTIALLY PASSED.** The solution build succeeded with 0 warnings and 0 errors. The full deterministic MTP run executed 170 tests: 170 passed, 0 failed, 0 skipped. Discovery listed 162 tests against an expected inventory of 169; one executed test remains unreconciled. CAT-DEF-001 and CAT-DEF-002 are resolved within their documented scope. No external provider requests were transmitted and expenditure was $0.00.

The milestone is partially passed because CAT-DEF-003 through CAT-DEF-008 remain open: pricing rates align with Fast rather than Standard, processing tier is not explicitly selected or verified, human approval and provider effective-date evidence are missing, the configured model is deprecated, and one executed test remains unreconciled. The proposed corrective task is **FIN-CATALOG-002 — Provider Pricing and Processing Tier Alignment**. This records a proposed task only; implementation of FIN-CATALOG-002 and FIN-LEDGER-001 was not started.

## Build and regression results

- **Build:** `dotnet build src\AIOrganizationPlatform.slnx --no-restore` succeeded; 0 warnings, 0 errors (1.10 seconds).
- **Discovery:** `dotnet test tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-build --list-tests` reported 162 tests.
- **Execution:** `dotnet test tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-build` executed 170; 170 passed, 0 failed, 0 skipped; runner duration 1.598 seconds.
- **Inventory reconciliation:** expected 169; executed 170 (+1). Discovery was 8 lower than execution. The supplied category arithmetic is 115 + 26 + 14 + 5 + 8 + 1 = 169; the extra executed case is not reconciled by the supplied inventory. The 162 discovery count is reported separately and is not substituted for execution.

| Category | Expected | Executed | Result |
|---|---:|---:|---|
| Previous regression baseline / remaining suite | 115 | 116* | All passed |
| Pricing configuration | 26 | 26 | All passed |
| Financial aggregation | 14 | 14 | All passed |
| Financial composition | 5 | 5 | All passed |
| Financial HTTP integration | 8 | 8 | All passed |
| Provider transport guard | 1 | 1 | Passed |
| **Total** | **169** | **170** | **170 passed** |

*The 116 is the 170 full-run total less the 54 cases in the five separately executed new families; the remaining case set was not isolated as a separate baseline run. One more execution than the stated 115 baseline is therefore unexplained. Test output contained eight non-failing HTTPS-redirection messages stating that the in-process host could not determine an HTTPS port.

## Production pricing verification

The checked-in production entry in `src/Agents.WebAPI/appsettings.json` is OpenAI / `gpt-4o-mini`, USD per million tokens, with rates $0.25 input, $0.125 cached input, and $1.00 output. The official OpenAI pricing page lists Standard rates of $0.15 / $0.075 / $0.60 and Fast rates of $0.25 / $0.125 / $1.00 for that model. Thus the configured rates match **Fast**, not Standard. The code/configuration does not state a processing tier; `StandardTextTokens` describes the supported billing profile, not the OpenAI processing tier.

The configured pricing ID is `8e94d694-4937-4b98-b743-b3a75d41d85e`. `EffectiveFrom` and `VerifiedAt` are both set to `2026-12-05T00:00:00Z`; these are organization-supplied metadata, not evidence that OpenAI published or made those rates effective on that date. No human approval record was found. The source reference is the official pricing page.

OpenAI's current model page marks GPT-4o mini deprecated. OpenAI defines deprecated models as usable until shutdown; the official deprecations page gives January 14, 2027 as the shutdown date for `gpt-4o-mini-2024-07-18`, with `gpt-6-luna` as the recommended replacement. No API call was made to test account-specific availability. The repository's pricing record and README default identify `gpt-4o-mini`; the deployment's runtime `OpenAI:Model` override is not available in checked-in configuration, so the active deployed value cannot be proven from this repository alone.

Sources: [OpenAI API pricing](https://developers.openai.com/api/docs/pricing), [GPT-4o mini model page](https://developers.openai.com/api/docs/models/gpt-4o-mini.md), and [OpenAI API deprecations](https://developers.openai.com/api/docs/deprecations), accessed 2026-12-05.

## CAT-DEF-001 and CAT-DEF-002

- **CAT-DEF-001: resolved in the inspected test hosts.** `SyntheticIntegrationTestHost.Configure` clears configuration sources and adds only in-memory synthetic settings; `CreateSettings` supplies one synthetic entry. `FinancialWebApplicationFactory`, `ApplicationCompositionTests`, and `WorkflowHttpIntegrationTests` use that builder. `ApplicationCompositionTests.FIN_CFG_009_ProductionCatalogLoadsConfiguredPricing` also asserts the production `gpt-4o-mini` entry is absent. The full suite passed, and existing regression assertions remain in place.
- **CAT-DEF-002: resolved for OpenAI clients constructed through the application composition.** `Program.cs` injects `OpenAIClientOptions` into `ChatClient`; all three `WebApplicationFactory<Program>` host setups install a rejecting `HttpClientPipelineTransport`. `USGH_007_ExternalProviderRequestsAreBlocked` calls the production-composed client and verifies the guard exception and positive guard count. All three workflow in-process HTTP cases and all eight financial HTTP cases passed.
- The guard is **not a process-wide network sandbox**. It protects requests using this injected OpenAI transport only. Source search found no other live `ChatClient`/`OpenAIClient` construction path; direct or future alternate networking paths would not be covered automatically.

## External access and financial boundary

- **External provider requests transmitted:** 0.
- **External API expenditure:** **$0.00**. The deliberate provider-guard test call was rejected inside the test process before transport to an external endpoint.
- Financial totals remain token-based calculations, not provider-confirmed invoices. The model omits processing-tier, multimodal, batch, region/private-inference, taxes, fees, discount, FX, durable ledger, invoice reconciliation, and human-approval workflows. These limitations and the tier/model lifecycle findings prevent this evaluation from approving the production entry for financial enforcement.

## Remaining deficiency register and proposed follow-up

| ID | Status | Deficiency |
|---|---|---|
| CAT-DEF-003 | Open | Configured rates match Fast rather than Standard pricing. |
| CAT-DEF-004 | Open | Processing tier is not explicitly selected or verified. |
| CAT-DEF-005 | Open | Human pricing approval evidence is missing. |
| CAT-DEF-006 | Open | Provider pricing effective date is unsubstantiated. |
| CAT-DEF-007 | Open | Configured model is deprecated. |
| CAT-DEF-008 | Open | One executed test remains unreconciled against the expected inventory. |

**Proposed corrective task:** FIN-CATALOG-002 — Provider Pricing and Processing Tier Alignment. This evaluation does not begin FIN-CATALOG-002 or FIN-LEDGER-001.

See `model-pricing-evaluation-brief.md` for evidence and source locations, `evaluation-results.json` for machine-readable current and historical results, and `identified-deficiencies.md` for the remaining boundaries.