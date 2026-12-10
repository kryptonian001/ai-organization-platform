# FIN-CATALOG-002 — Independent Evaluation Report

**Evaluation date:** 2026-12-05  
**Final determination:** **PARTIALLY PASSED**  
**Evaluated model:** `gpt-6-luna`  
**Authorized requested tier:** `Standard`  
**Native request tier:** `default`  
**Chat Completions `reasoning_effort`:** `none`

## Scope and safeguards

This was a read-only source/dependency/build/test evaluation. Only the four requested evaluation documents were created. Source, tests, dependencies, and application configuration were not changed. No live application listener was started; no provider request was transmitted; external provider API expenditure was **$0.00**. Provider pricing references were checked against public OpenAI documentation, not through an API call.

## Executive finding

The implementation enforces the requested model/tier in direct synthetic-transport tests and in the actual four keyed employee-client registrations. The serialized Chat Completions requests use `model=gpt-6-luna`, `service_tier=default`, and `reasoning_effort=none`; model overrides and caller-supplied native-option factories are rejected. Integration coverage also exercises actual MAF agent execution, structured output, a tool-calling iteration, and a sequential workflow. Pricing lookup and calculation use provider, model, processing tier, and effective time; actual tier takes precedence, unknown/unsupported tiers do not become actual Standard, and unsupported billing is surfaced as estimates or unpriced results.

The configured short-context Standard and Fast rates match current published rates. However, the checked-in pricing entries do not contain the effective-date, verification, approver, approval-time, or approval-reference fields that the configuration loader requires. The accompanying approval record explicitly remains pending and contains no evidence. Consequently, the default checked-in financial configuration is not independently approval-ready and cannot supply a valid catalog without external overrides. The provider-effective date is unknown. No live account/tier acceptance, full billing capture, or invoice reconciliation was attempted or verified.

## Task 1 — Architecture, dependencies, client lifetime

- Provider SDK types (`OpenAI.Chat`, `ChatCompletion`, `StreamingChatCompletionUpdate`, `ChatServiceTier`) are used in `src/AI.OpenAI/AI.OpenAI/OpenAIProcessingTierChatClient.cs`. The provider integration project references `Organization.Contracts`, `Microsoft.Extensions.AI.Abstractions`, and `OpenAI`; generic `Organization.Contracts` and `Organization.Application` do not reference the OpenAI SDK. `Agents.Runtime` uses the generic `IChatClient` abstraction and contracts. `Agents.WebAPI/Program.cs` uses provider types only at the composition boundary to construct the SDK client.
- Dependency direction is consistent with the separation: Contracts are provider-independent; Application depends on Contracts; Infrastructure implements application interfaces and uses contracts; WebAPI composes these and the provider adapter. Financial calculator/catalog interfaces and usage contracts contain no SDK types.
- `Program.cs` registers `OpenAIClientOptions`, then creates one provider `ChatClient` per keyed role and returns it wrapped by `OpenAIProcessingTierChatClient` and `UsageTrackingChatClient`. The service provider owns the keyed singleton chain; the wrappers are `DelegatingChatClient`s and disposal cascades through the wrapped client. Tests dispose clients and async-dispose their host factories.
- The four active keyed employee roles are `CTO`, `SRE`, `SoftwareEngineer`, and `QAEngineer`. No unkeyed/raw `IChatClient` registration or active bypass was found. The commented-out legacy construction in `Program.cs` is inactive. The active direct construction is the configured path and is wrapped before being registered.
- Resolved relevant package versions: .NET target `net10.0`; SDK selected by `global.json` `11.0.100` (`latestPatch`); `OpenAI` `2.14.0`; `Microsoft.Extensions.AI.Abstractions` `11.0.1`; `Microsoft.Agents.AI`, `.OpenAI`, and `.Workflows` `1.28.0`; `Microsoft.Agents.AI.DevUI` and `.Hosting` `1.13.0-preview.260703.1`; `Microsoft.Agents.AI.Hosting.OpenAI` `1.13.0-alpha.260703.1`; `System.ClientModel` `1.16.0` in the WebAPI/test resolved graph; test runner `Microsoft.Testing.Platform` `2.5.3` (transitive), `Microsoft.NET.Test.Sdk` `18.12.0`, and `xunit.v3` `4.0.4`. The isolated `AI.OpenAI` project graph resolves `System.ClientModel` `1.15.0` when considered without the WebAPI's other dependencies.
- Compared with the tracked project manifests, existing package versions were not upgraded. The new isolated provider project adds the required `OpenAI` `2.14.0` reference; project references were added to wire it into the application. No raw-client bypass was introduced.

**Result:** Pass for generic/provider boundary, dependency direction, and actual composition. Client-chain ownership/disposal is consistent with the singleton registrations and delegating wrappers; no live host lifecycle was tested.

## Task 2 — Request enforcement

`OpenAIProcessingTierChatClient` clones incoming `ChatOptions`, rejects a different `ModelId`, rejects a caller-supplied `RawRepresentationFactory`, and sets its own native factory. The factory supplies `ChatServiceTier.Default` and patches `reasoning_effort` to `none`. Original caller options remain unchanged.

Direct tests in `OpenAIProcessingTierTests` use synthetic JSON/SSE `HttpMessageHandler` responses and inspect the serialized request body. They verify the target model and all required request fields, reject model/native-factory overrides before transport, and check original-options immutability. `ProcessingTierCompositionIntegrationTests` replace the provider transport in the real `Program` registrations and verify all four keyed roles. Separate MAF tests execute a real registered agent, structured output, a tool-call loop (both requests), and the four-request sequential workflow; every captured request is checked.

The synthetic response handler returns locally supplied response bodies and has no forwarding/network path. The original rejecting transport is separately installed by `SyntheticIntegrationTestHost`; its test exercises the composed production client and confirms rejection. These are deterministic in-process tests, not evidence that an OpenAI account accepts the tier.

**Result:** Pass for synthetic request enforcement, application composition, and tested MAF paths. Live tier acceptance remains unverified.

## Task 3 — Metadata and usage accounting

The adapter reads native nonstreaming and streaming response representations. `default` maps to the Standard processing-tier contract; `priority` and `fast` map to Fast; unknown provider values are retained as `Unsupported:<value>`. The streaming usage tracker collects tier metadata across updates: repeated identical values remain known, different values become `Unsupported:ConflictingResponseTiers`, and missing values remain null. The financial calculator only uses the requested tier when actual tier is absent and marks the result Estimated; unsupported or conflicting tier strings produce no calculated amount.

Synthetic provider tests verify nonstreaming Standard/Fast, unsupported `flex`, missing nonstreaming metadata, repeated identical streaming metadata, and a conflicting streaming response. Generic usage-tracker tests verify unknown/blank tier data, conflicts, and early stream abandonment. Existing usage tests continue to assert token totals, cached-token handling, model, request/execution/assignment correlation, and completed/failed/cancelled/incomplete statuses; the full suite passed.

**Coverage limitation:** Synthetic OpenAI transport tests do not exercise unsupported or missing tier metadata in an SSE response, nor combine provider-native tier metadata with provider-stream failure, cancellation, or early consumer termination. Generic tracker tests cover the corresponding stream lifecycle/status behavior using mocked `IChatClient` streams, so provider-specific error-path metadata propagation remains unverified. No unsupported or conflicting metadata is transformed into an actual Standard value by the inspected code.

## Task 4 — Published rates, approval, and calculation

### Independent published pricing check

On 2026-12-05 the official GPT-6 Luna model page and OpenAI API pricing page were checked:

- Standard short context (at or below 272K input tokens): **$0.10 input, $0.01 cached input, $0.50 output per 1M tokens**.
- Fast short context: **$0.20 input, $0.02 cached input, $1.00 output per 1M tokens** (2× Standard).
- The Standard table also lists cache-write prices of **$0.125 per 1M (30-minute)** and **$0.25 per 1M (12-hour)**; Fast doubles these. Cache-write billing is a distinct dimension from cached-input reads.
- Requests above 272K input tokens have different long-context rates; the model page describes 2× input/cache and 1.5× output rates for the full request. The configured entries cap support at 272,000 input tokens, and the calculator rejects larger input counts.
- The model page confirms Chat Completions function calling requires `reasoning_effort=none`, and identifies Chat Completions as a supported endpoint.

Sources: [GPT-6 Luna model page](https://developers.openai.com/api/docs/models/gpt-6-luna), [OpenAI API pricing](https://developers.openai.com/api/docs/pricing). These public pages establish published current rates, not a historical provider-effective date or account-specific availability.

The two checked-in pricing IDs are `65ed2e8c-2a81-48d3-82b8-1598e3d811e1` (Standard) and `4af914ba-e551-489a-87e8-ccfb40bcba32` (Fast). Their short-context token rates match the published values. The IDs identify pricing definitions; they are not approval evidence.

For the Standard test usage (1,000 input, of which 200 cached, and 500 output), independently calculated cost is `(800 × 0.10 + 200 × 0.01 + 500 × 0.50) / 1,000,000 = $0.000332`. Under Fast it is `$0.000664`. The target-model Standard arithmetic test asserts the former; tier-selection tests exercise actual-tier pricing with synthetic rates and confirm that Fast doubles their Standard example. No separate target-model test asserts the `$0.000664` Fast arithmetic, but the inspected catalog/calculator use the matching Fast entry.

### Effective dates and approval evidence

The catalog selects the latest `EffectiveFrom` no later than usage start, with exact provider (case-insensitive), model, and tier matching. It validates required approver/approval/verification values and timestamp ordering (`VerifiedAt <= ApprovedAt <= EffectiveFrom`). If a provider-effective date is supplied, organization effective pricing cannot predate it; a null provider-effective date is deliberately allowed and is covered by a test.

The production configuration does **not** contain `EffectiveFrom`, `VerifiedAt`, `ApprovedBy`, `ApprovedAt`, or `ApprovalReference` for either entry. `docs/research/gpt-6-luna-pricing-approval.md` leaves verification/approval fields blank and states “Pending human review.” Tests validate synthetic approval fields and their ordering only; `SYNTHETIC-TEST-APPROVAL` is not actual approval evidence. No evidence substantiates a provider-effective date. The parser accepts any nonempty HTTPS source/reference and does not resolve it to an approval record.

Because `Program.cs` loads and eagerly resolves pricing at startup and the parser requires these fields, the checked-in pricing data alone is insufficient. The README acknowledges that verified metadata must be supplied through external configuration. The application composition tests replace all configuration with synthetic values and therefore do not demonstrate that the default checked-in catalog starts successfully.

### Cost classification and unsupported billing

The calculator uses a reported actual tier/model when present; requested tier/model fallback is marked Estimated. Unsupported actual tiers return UnsupportedPricing; no matching price for that actual tier returns MissingPricing (no tier fallback). Missing both tiers returns IncompleteUsage. Long-context input is rejected. Reconciliation-required catalog entries yield Estimated cost. Token-derived amounts are estimates/calculations only—not invoices, conservative spending bounds, or reservation settlement evidence.

The catalog explicitly sets `RequiresAdditionalBillingReconciliation=true`. The supported calculator handles text input, cached-input reads when reported, and output only. Cache-write tokens/duration are not captured/priced; long-context rates, regional/data-residency and other uplifts, background-window pricing, private inference, batch/flex, tool-specific fees, taxes, discounts, FX, and other billing dimensions are not established by this token model. These limitations must remain disclosed; the model cannot establish complete provider billing or invoice reconciliation.

## Task 5 — Build, deterministic suite, and isolation

- Full solution command: `dotnet build src\AIOrganizationPlatform.slnx` — **passed**, 0 warnings, 0 errors.
- Test runner: the `global.json` config selects Microsoft.Testing.Platform; command: `dotnet test tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-build` — **234 passed, 0 failed, 0 skipped**.
- Independent test-list command: `dotnet test tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-build --list-tests` — **226 discovered**.
- Expected minimum: **211** (provided 170-case previous baseline plus at least 41 expected new cases). Executed count exceeds the minimum by 23. Discovery is 8 below execution. The historical baseline evidence is an aggregate count, not a case-ID manifest; therefore exact identity reconciliation of all 170 prior cases against this run cannot be independently demonstrated. The current complete suite did pass, and the current execution count is 64 greater than the historical 170.
- Test inventory discrepancy: list-tests discovery `226` versus execution `234` remains **unreconciled**; the actual run summary, not discovery, is the source for executed totals. This keeps the inventory acceptance partially open.
- The integration host clears configuration sources and installs only synthetic configuration. Its catalog tests assert only the test model is available, not production GPT-6 Luna pricing. The production-composed request guard still rejects outbound requests. The synthetic handler directly returns local JSON/SSE and does not forward network requests. No live listener or provider request was started.

## Task 6 — Acceptance and final determination

| Acceptance area | Result |
|---|---|
| Provider SDK isolation from generic contracts/services | Pass |
| SDK client in actual keyed composition, four roles | Pass |
| Request model/tier/reasoning enforcement and caller-option rejection | Pass in deterministic synthetic tests |
| Structured output, tool iteration, sequential MAF workflow | Pass in deterministic integration tests |
| Response tier mapping, conflicts/unsupported/missing behavior | Pass for tested paths; provider stream error-path coverage incomplete |
| Token accounting and correlation regressions | Current full suite passed; exact old baseline membership not independently matched |
| Standard/Fast short-context published price alignment | Pass |
| Effective-dated provider/model/tier lookup and validation | Pass in code/tests; provider effective date itself is unknown |
| Actual human approval evidence | **Fail / unresolved** |
| Default checked-in production pricing configuration completeness | **Fail / unresolved** without external metadata overrides |
| No unsupported billing represented as a complete invoice | Pass by disclosure/estimate classification; complete billing not supported |
| Full deterministic test execution and threshold | Pass numerically (234 ≥ 211); inventory reconciliation remains open (226 vs 234) |
| Account availability, live tier acceptance, complete billing, invoice reconciliation | **Not tested / not claimed** |

See `identified-deficiencies.md` and `evaluation-results.json` for the individual CAT-DEF dispositions and machine-readable results. No FIN-LEDGER-001 or subsequent task was implemented.

**Final determination: PARTIALLY PASSED.** Core request enforcement, integration coverage, standard/fast short-context rates, effective tier-aware costing, and full current test execution pass. The approval/effective-date evidence and default production pricing metadata are deficient, and test discovery/execution plus exact baseline identity are not reconciled. No provider-account or complete-billing claim is made.