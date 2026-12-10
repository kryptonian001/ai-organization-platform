# FIN-PRICE-001 — Independent Model Pricing and Cost Calculation Evaluation Brief

**Evaluation date:** 2026-12-05  
**Repository:** AI Organization Platform  
**Evaluation mode:** Authorized read-only inspection, full solution build, deterministic tests, and evaluation-document creation.  
**Financial boundary:** Calculated token amounts are not provider-confirmed invoices.

## Prior evaluation determination (historical)

The earlier evaluation recorded a 115-case run (41 financial and 74 baseline cases), an empty production pricing catalog, and source-only endpoint review. Those results are preserved below and in `evaluation-results.json` as historical evidence; they are not the current final regression run. The current checked-in production configuration now contains a GPT-4o mini price entry, and the current HTTP integration tests exercise the financial endpoint.

This evaluation updates the nearest existing four records under `docs/evaluations/model-pricing/`. The requested `docs/evaluations/pricing-catalog/` path and `pricing-catalog-evaluation-brief.md` did not exist, so no duplicate files were created. The prior request omitted the text for Task 6; this record completes it as a final completion determination. This run changed evaluation documents only; source, tests, dependencies, and application configuration were not changed. Other worktree changes were preserved.

## Build and package versions

- Full solution build via Visual Studio `run_build`: **successful**.
- `global.json` selects .NET SDK **11.0.100**, `latestPatch` roll-forward; the projects target **net10.0**.
- Direct package versions inspected in project files:

| Package | Version |
|---|---|
| Microsoft.Agents.AI | 1.28.0 |
| Microsoft.Agents.AI.OpenAI | 1.28.0 |
| Microsoft.Agents.AI.Workflows | 1.28.0 |
| Microsoft.Agents.AI.DevUI | 1.13.0-preview.260703.1 |
| Microsoft.Agents.AI.Hosting | 1.13.0-preview.260703.1 |
| Microsoft.Agents.AI.Hosting.OpenAI | 1.13.0-alpha.260703.1 |
| Microsoft.Extensions.AI.Abstractions | 11.0.1 |
| Microsoft.AspNetCore.Mvc.Testing | 10.0.0 |
| Microsoft.NET.Test.Sdk | 18.12.0 |
| Moq | 4.21.0 |
| xunit.v3 | 4.0.4 |
| xunit.runner.visualstudio | 4.0.2 |
| OpenTelemetry.Api | 1.21.0 |
| coverlet.collector | 10.1.1 |

These are declared direct package versions; this evaluation does not claim a separate transitive dependency lockfile audit.

## Prior test inventory and execution (historical)

The previous `AgentEvaluationTests` run through Visual Studio Test Explorer reported **115 executed: 115 passed, 0 failed, 0 skipped**. This is historical evidence, not the current execution.

| Prior inventory | Expected | Executed | Passed | Failed | Skipped |
|---|---:|---:|---:|---:|---:|
| Pricing catalog tests | 14 | 14 | 14 | 0 | 0 |
| Usage cost calculator tests | 27 | 27 | 27 | 0 | 0 |
| New financial tests | 41 | 41 | 41 | 0 | 0 |
| Baseline deterministic regression tests | 74 | 74 | 74 | 0 | 0 |
| **Prior total** | **115** | **115** | **115** | **0** | **0** |

The earlier `get_tests` query reported 107, eight fewer than that execution. The current MTP discovery and run are recorded separately in the final evaluation section below.

### Individual new financial test results

Every family below passed; theory `cases` indicates the number of separately executed data rows. The list therefore sums to 14 catalog and 27 calculator executions.

| Test ID | Test | Cases | Result |
|---|---|---:|---|
| FIN_CAT_001 | FindsMatchingPricing | 1 | Passed |
| FIN_CAT_002 | SelectsHistoricalPricing | 1 | Passed |
| FIN_CAT_003 | RejectsFuturePricing | 1 | Passed |
| FIN_CAT_004 | UnknownModelReturnsNull | 1 | Passed |
| FIN_CAT_005 | ProviderIsolation | 1 | Passed |
| FIN_CAT_006 | DuplicateVersionRejected | 1 | Passed |
| FIN_CAT_007 | InvalidRatesRejected | 4 | Passed |
| FIN_CAT_008 | DuplicatePricingIdRejected | 1 | Passed |
| FIN_CAT_009 | EmptyCatalogReturnsNull | 1 | Passed |
| FIN_CAT_010 | ProviderMatchingIgnoresCase | 1 | Passed |
| FIN_CAT_011 | ModelMatchingIsExact | 1 | Passed |
| FIN_CALC_001 | CalculatesExactCost | 1 | Passed |
| FIN_CALC_002 | NoCachedTokens | 1 | Passed |
| FIN_CALC_003 | AllInputCached | 1 | Passed |
| FIN_CALC_004 | ZeroUsageCostsZero | 1 | Passed |
| FIN_CALC_005 | MissingUsageIsUnknown | 3 | Passed |
| FIN_CALC_006 | UnknownModelHasNoCost | 1 | Passed |
| FIN_CALC_007 | ActualModelTakesPrecedence | 1 | Passed |
| FIN_CALC_008 | RequestedModelFallback | 1 | Passed |
| FIN_CALC_009 | UnknownCachedCountEstimated | 1 | Passed |
| FIN_CALC_010 | InvalidCountsRejected | 4 | Passed |
| FIN_CALC_011 | InconsistentTotalRejected | 1 | Passed |
| FIN_CALC_012 | MissingCachedRate | 1 | Passed |
| FIN_CALC_013 | PreservesCorrelation | 1 | Passed |
| FIN_CALC_014 | PreservesSubCentPrecision | 1 | Passed |
| FIN_CALC_015 | UsesHistoricalPrice | 1 | Passed |
| FIN_CALC_016 | NonCompletedUsagePriced | 3 | Passed |
| FIN_CALC_017 | UnsupportedCurrency | 1 | Passed |
| FIN_CALC_018 | MissingTotalDoesNotBlockCost | 1 | Passed |
| FIN_CALC_019 | EmptyPricingCatalog | 1 | Passed |
| FIN_CALC_020 | RepeatedCalculationSameCost | 1 | Passed |

All 74 pre-existing deterministic regression cases passed in the same full run. The regression count matches the supplied baseline; they are not counted as new pricing cases.

## Architecture and provider independence

The project direction observed in project references is:

- `Organization.Contracts` has no project references and defines pricing/usage data contracts.
- `Organization.Application` references Contracts; financial calculation uses `IModelPricingCatalog` and contracts.
- `Organization.Infrastructure` references Application and Contracts and implements the in-memory catalog.
- `Agents.WebAPI` composes Application, Contracts, Infrastructure, and Agents.Runtime.

The financial catalog and calculator do not depend on OpenAI/provider SDK types. Their provider independence is at the calculation boundary: provider and model names are keys supplied alongside usage. The API's usage capture integration is separately wired to an OpenAI chat client; this evaluation does not establish that all provider integration surfaces report complete usage.

## Pricing catalog behavior and history

`ModelPricing` stores a stable `PricingId`, provider/model, currency, standard input rate, optional cached-input rate, output rate, `EffectiveFrom`, and a source-reference string. The in-memory catalog copies the supplied entries, validates them, rejects duplicate IDs and duplicate effective definitions, and does not mutate prior entries. It has no separate `EffectiveTo` or explicit version field; the effective-dated record and ID act as the version identity.

`Find(provider, model, effectiveAt)` matches provider case-insensitively and model exactly (ordinal), filters to `EffectiveFrom <= effectiveAt`, and selects the latest effective date. `UsageCostCalculator.Calculate` passes `usage.StartedAt`; it does not use completion time or calculation time for selecting a price. Catalog and calculator history tests passed with a later price while retaining the earlier selection for earlier request time. This establishes behavior for the configured in-memory records, not persistence or external historical price correctness.

The catalog rejects empty IDs and blank provider/model/currency/source reference, negative standard/cached/output rates, cached rates greater than standard input, duplicate pricing IDs, and duplicate provider/model/effective-time definitions. Currency other than USD is rejected as unsupported at calculation time (null monetary fields); the catalog itself can hold non-USD currency definitions. Test cases cover duplicate IDs, duplicate effective versions, invalid negative/relative rates, and unsupported currency.

## Independent pricing arithmetic and precision

For the synthetic test example:

- Standard input rate = **$2.50 / 1,000,000 tokens**
- Cached input rate = **$0.50 / 1,000,000 tokens**
- Output rate = **$10.00 / 1,000,000 tokens**
- Input = 1,000; cached input = 200; uncached input = 800; output = 500

Independent calculation:

- Uncached input: `800 / 1,000,000 × $2.50 = $0.002`
- Cached input: `200 / 1,000,000 × $0.50 = $0.0001`
- Output: `500 / 1,000,000 × $10.00 = $0.005`
- Total: `$0.002 + $0.0001 + $0.005 = $0.0071`

This confirms cached tokens are subtracted from the standard-rate input count before cached-rate pricing, so they are not charged twice in the tested case. Source uses `decimal` throughout and performs no cent rounding. The one-input/one-output test yields `$0.0000025 + $0.00001 = $0.0000125`; the sub-cent precision assertion passed. Explicit known zero token counts produce a zero amount; unknown counts do not.

The arithmetic is a rate calculation over reported tokens, not a provider-confirmed invoice. No tax, fee, discount, tier, currency conversion, billing rounding, or reconciliation adjustment is included.

## Unknown usage, model selection, statuses, and correlation

- Missing required input or output count returns `IncompleteUsage` and null cost components/total. The calculator does not convert an unknown amount into zero.
- Missing pricing and unknown model return null monetary values (`MissingPricing`); unsupported currency or unavailable cached rate when cached tokens are present returns null monetary values (`UnsupportedPricing`).
- Explicit zero counts remain zero and are calculated as zero.
- Negative input, output, total, or cached count; cached count above input; or inconsistent reported total are `InvalidUsage` with null monetary totals.
- A reported total count may be absent without blocking the calculation when input and output are present and consistent information is otherwise available; its absence is not interpreted as zero spend.
- Actual model, when present, is priced in preference to requested model. Requested-model fallback is explicitly `Estimated` with a reason.
- Unknown cached-token count with positive input charges all input at standard input rate and marks the result `Estimated`; this is an explicit financial assumption, not measured cached usage.
- Failed, cancelled, and incomplete requests with the tested complete token counts still receive a numeric calculation marked `Estimated`, with a reason warning usage may be incomplete. Where required token counts are absent, the amount remains unknown.
- `UsageCostRecord` preserves request ID, execution ID, assignment ID, agent name, provider, selected/fallback model, pricing ID, and currency. The correlation test asserted request, execution, assignment, agent, provider, and pricing identifier. It does not persist those records.
- Repeated calculation assertions confirm the same request ID, pricing ID, amount, and status for identical input. The calculation timestamp can differ. This is repeatability, not exactly-once accounting or idempotent posting.

Potential capture boundary: the calculator can only classify the data represented by `TokenUsageRecord`. It cannot infer whether a provider adapter's numeric zero is an explicit provider report or a default standing in for omitted usage.

## DI and production pricing assessment

The earlier evaluation's statement that the production catalog was empty is historical and superseded by the current checked-in `src/Agents.WebAPI/appsettings.json` entry. `Program.cs` now loads `Financial:Pricing:Entries` into `InMemoryModelPricingCatalog`, eagerly resolves the catalog during startup, and validates pricing for the configured OpenAI model. The current production record and authoritative-rate comparison are documented in the final evaluation section below. The synthetic integration-host price remains isolated from production configuration.

## Development cost endpoint assessment (current HTTP evidence)

`/test/usage/{executionId}/cost` is mapped only in Development by `Program.cs`. All eight current financial HTTP integration cases passed using in-process HTTP routing and JSON parsing. The tests verify calculated, estimated, unknown, and mixed results; bad/unknown IDs; absence of both `completeCostTotal` and `CompleteCostTotal` in serialized JSON; and Production isolation after seeding an existing usage record. Earlier endpoint source-only concerns about untested serialization and endpoint isolation are superseded for these asserted behaviors. This does not establish invoice reconciliation or financial persistence.

## Financial limitations and remaining deficiencies

This work does not establish or implement:

- provider-confirmed invoice amounts, provider billing reconciliation, or complete provider usage capture;
- pricing ingestion, authoritative source validation, durable effective-dated price storage, or immutable price snapshots on calculated records;
- financial persistence, durable ledger, atomic charge reservation, or exactly-once accounting;
- budget limits/enforcement or reservation settlement;
- rates for non-token charges, other token subcategories, image/audio/video, tool/request charges, provider-specific tiers, tax, fees, discounts, or currency conversion;
- invoice-compatible rounding or reconciliation policy.

The remaining financial limitations and current pricing concerns are in `identified-deficiencies.md`.

## FIN-CATALOG-001 final regression evaluation (current run)

### Build and MTP inventory

- Full solution command: `dotnet build src\AIOrganizationPlatform.slnx --no-restore` — **succeeded**, 0 warnings, 0 errors; 1.10 seconds.
- MTP discovery command: `dotnet test tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-build --list-tests` — **162 discovered/listed tests**.
- MTP execution command: `dotnet test tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-build` — **170 executed: 170 passed, 0 failed, 0 skipped**, 1.598 seconds.
- Expected inventory: 115 prior baseline + 26 pricing-configuration + 14 aggregation + 5 composition + 8 financial HTTP + 1 provider guard = **169**. Actual execution was **170**, one above expected. The MTP list count is **8 below** the execution count. The extra execution has not been reconciled to the supplied inventory; these counts are reported independently, not silently normalized.

| Category | Expected | MTP-filtered execution | Result |
|---|---:|---:|---|
| Pricing configuration | 26 | 26 | Passed |
| Financial aggregation | 14 | 14 | Passed |
| Financial composition | 5 | 5 | Passed |
| Financial HTTP integration | 8 | 8 | Passed |
| Provider transport guard | 1 | 1 | Passed |
| Named additions subtotal | 54 | 54 | Passed |
| Prior baseline / remaining suite | 115 | 116* | Passed in full run |
| **Total** | **169** | **170** | **Passed** |

*116 is the full-run remainder after subtracting the 54 separately filtered new cases, not an independently filtered baseline. The additional case above the stated 115 remains unidentified. The test log emitted eight non-failing `Failed to determine the https port for redirect` messages from in-process hosting.

### Production model pricing: authoritative-source check

The production pricing entry at `src/Agents.WebAPI/appsettings.json:11-24` identifies provider `OpenAI`, model `gpt-4o-mini`, currency USD, rates $0.25 input / $0.125 cached input / $1.00 output per 1M tokens, pricing ID `8e94d694-4937-4b98-b743-b3a75d41d85e`, `EffectiveFrom` and `VerifiedAt` `2026-12-05T00:00:00Z`, and source reference `https://developers.openai.com/api/docs/pricing`.

OpenAI's official pricing page lists Standard at $0.15 input / $0.075 cached input / $0.60 output and Fast at $0.25 / $0.125 / $1.00 for GPT-4o mini. The configured values therefore match **Fast**, not Standard. The entry's `StandardTextTokens` billing profile names a text-token billing shape; it does not identify a processing tier. Neither `ModelPricing` nor the checked-in OpenAI client construction selects a Fast tier, so the applicable rate is not verified for actual production requests. The page was accessible; this is a confirmed pricing-tier discrepancy, not a blocked research result.

The dates are organization-selected values in configuration; the current provider page does not establish the historical start date of these rates. `VerifiedAt` is metadata, not independent verification evidence. No human approval evidence was found. The README calls `gpt-4o-mini` the default model, but the deployed `OpenAI:Model` value can be supplied outside checked-in configuration and was not available to inspect.

OpenAI's [GPT-4o mini model page](https://developers.openai.com/api/docs/models/gpt-4o-mini.md) marks the model deprecated. OpenAI's deprecation policy says deprecated models remain usable until shutdown; its [API deprecations page](https://developers.openai.com/api/docs/deprecations) lists `gpt-4o-mini-2024-07-18` shutdown on **2027-01-14**, announced 2026-10-14, and recommends `gpt-6-luna`. No API call was made to test account-specific availability. The pricing table lists current published rates, but it does not establish a provider historical effective date for the configured entry.

Authoritative sources accessed 2026-12-05: [Pricing](https://developers.openai.com/api/docs/pricing), [GPT-4o mini](https://developers.openai.com/api/docs/models/gpt-4o-mini.md), [Deprecations](https://developers.openai.com/api/docs/deprecations).

### CAT-DEF-001 — integration pricing configuration isolation

`tests/AgentEvaluationTests/Infrastructure/SyntheticIntegrationTestHost.cs:16-37` creates one synthetic pricing entry. Lines 40-50 clear `IConfiguration` sources before adding the in-memory collection. The financial host uses this helper at `FinancialWebApplicationFactory.cs:48-69`; the other `WebApplicationFactory<Program>` hosts use it at `Usage/ApplicationCompositionTests.cs:17-29` and `Usage/WorkflowHttpIntegrationTests.cs:29-40`. Thus inherited appsettings, environment variables, and secrets cannot contribute pricing entries in those hosts. The composition test at `ApplicationCompositionTests.cs:47-67` checks the synthetic model is available and the production `gpt-4o-mini` entry is absent. The existing role/client/context/workflow assertions remain in place. The complete current MTP run passed.

### CAT-DEF-002 — outbound provider transport guard

`src/Agents.WebAPI/Program.cs:45-60` registers and injects `OpenAIClientOptions` into the only live `new ChatClient(...)` construction found in the source search. `SyntheticIntegrationTestHost.cs:52-64` replaces those options in all three integration-host configurations with `HttpClientPipelineTransport` backed by `ExternalProviderRequestGuard` (`:68-96`). `ApplicationCompositionTests.USGH_007_ExternalProviderRequestsAreBlocked` at lines 69-89 sends a call through the application-composed keyed client and asserts a guard exception plus a positive blocked-request count. This exercises the actual OpenAI SDK transport rather than a synthetic provider response. The guard stops the request inside the process before network transmission. It is not a process-wide network sandbox and does not protect unrelated direct HTTP or socket code; no other active provider-client construction path was found. The three workflow HTTP cases and eight financial endpoint cases passed, confirming in-process TestServer HTTP continues to work.

- **External provider requests transmitted:** 0.
- **External API expenditure:** **$0.00**.
- The guard test intentionally attempts a provider operation; rejection occurs before external transmission. No live listener or live agent was started.

### Task 6 — Final completion determination and remaining boundaries

**PARTIALLY PASSED.** The complete solution build succeeded with 0 warnings and 0 errors. The full deterministic MTP run executed 170 tests: 170 passed, 0 failed, 0 skipped. Discovery listed 162 tests against an expected inventory of 169, leaving one executed test unreconciled. CAT-DEF-001 and CAT-DEF-002 are resolved within the scopes above. External provider requests transmitted: **0**; external API expenditure: **$0.00**.

The following deficiencies remain registered:

| ID | Status | Finding |
|---|---|---|
| CAT-DEF-003 | Open | Configured rates match Fast rather than Standard pricing. |
| CAT-DEF-004 | Open | Processing tier is not explicitly selected or verified. |
| CAT-DEF-005 | Open | Human pricing approval evidence is missing. |
| CAT-DEF-006 | Open | Provider pricing effective date is unsubstantiated. |
| CAT-DEF-007 | Open | Configured model is deprecated. |
| CAT-DEF-008 | Open | One executed test remains unreconciled against the expected inventory. |

**Proposed corrective task:** **FIN-CATALOG-002 — Provider Pricing and Processing Tier Alignment.** This is a proposed follow-up only; implementation of FIN-CATALOG-002 and FIN-LEDGER-001 was not started. No source, test, dependency, or production pricing change was made.

Costs remain token-derived amounts rather than provider invoices. The implementation does not establish complete provider usage capture, durable ledger/accounting, exactly-once posting, budgets, atomic reservations, tax/fee/discount/FX handling, invoice reconciliation, or modality/tier-specific pricing. See `identified-deficiencies.md` for the remaining findings.
