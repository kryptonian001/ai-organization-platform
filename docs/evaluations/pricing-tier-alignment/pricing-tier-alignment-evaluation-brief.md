# FIN-CATALOG-002 — Provider Pricing and Processing Tier Alignment
## Independent Evaluation Brief

**Date:** 2026-12-05  
**Determination:** **PARTIALLY PASSED**  
**Scope:** Independent evaluation of the developer's implementation; no implementation work performed.

## Executive summary

The provider adapter and application composition enforce the authorized `gpt-6-luna` Standard configuration in deterministic tests: outgoing Chat Completions JSON has `model=gpt-6-luna`, `service_tier=default`, and `reasoning_effort=none`. Caller model overrides and native options factories are rejected without mutating original options. Tests cover each of the four keyed employee clients, a registered MAF agent, structured output, repeated tool calls, and all four sequential workflow requests. The financial catalog/calculator are tier-aware, actual tier takes precedence, unsupported/conflicting metadata is not treated as actual Standard, and token-derived estimates are identified as estimates.

Official current short-context rates match both checked-in rate tiers. Material deficiencies remain: no human approval evidence exists; no provider-effective date is substantiated; required approval/effective metadata is missing from checked-in entries; default catalog startup therefore depends on external metadata overrides; and MTP discovery (226) differs by eight from execution (234). No account-specific or invoice-level claim is made.

## Exact source locations

- Provider-only decorator and tier parsing: `src/AI.OpenAI/AI.OpenAI/OpenAIProcessingTierChatClient.cs` (request option cloning/guards, native options, service-tier mapping, response metadata).
- Provider project package/reference boundary: `src/AI.OpenAI/AI.OpenAI/AI.OpenAI.csproj`.
- Actual registration and catalog startup validation: `src/Agents.WebAPI/Program.cs:38-76,101-115`.
- Required Standard runtime settings: `src/Agents.WebAPI/Configuration/OpenAIRuntimeSettings.cs:26-46`.
- Required pricing and approval metadata parser: `src/Agents.WebAPI/Configuration/ModelPricingConfiguration.cs:30-132`.
- Configured rate entries and IDs: `src/Agents.WebAPI/appsettings.json:11-38`.
- Tier/effective-time selection and approval-order validation: `src/Organization.Infrastructure/Financial/InMemoryModelPricingCatalog.cs:35-73,112-158`.
- Actual-tier precedence, unknown/unsupported behavior, context cap, estimate classification: `src/Organization.Application/Services/Financial/UsageCostCalculator.cs`.
- Generic usage accounting and streaming-tier accumulation: `src/Agents.Runtime/Middleware/UsageTrackingChatClient.cs:31-319` and `src/Agents.Runtime/Middleware/StreamingProcessingTierAccumulator.cs`.
- Direct synthetic request/metadata assertions: `tests/AgentEvaluationTests/Usage/OpenAIProcessingTierTests.cs:33-119`.
- Actual four-role registration and MAF paths: `tests/AgentEvaluationTests/Usage/ProcessingTierCompositionIntegrationTests.cs:56-144`.
- Local response-only transport and rejecting transport: `tests/AgentEvaluationTests/Infrastructure/SyntheticOpenAIResponseHandler.cs:7-39` and `SyntheticIntegrationTestHost.cs:16-104`.
- Pricing arithmetic/approval/context tests: `tests/AgentEvaluationTests/Financial/ProcessingTierFinancialTests.cs:20-149`.
- Approval evidence artifact: `docs/research/gpt-6-luna-pricing-approval.md` (blank approval fields; pending human review).
- Runtime setup limitation: `src/Agents.WebAPI/README.md` (states verified approval metadata must be supplied externally).

## Architecture and exact resolved versions

Provider types are isolated from the generic financial/application and usage-contract projects. `AI.OpenAI` is the provider adapter; WebAPI is the composition boundary. Contracts have no provider SDK reference, Application depends on Contracts, and Runtime uses generic `IChatClient`. `Program.cs` creates one SDK client for each keyed role and wraps it first with the tier adapter, then the usage tracker. No active unkeyed client registration or bypass was found. DI owns the returned singleton wrapper chains; delegating-client disposal cascades to the inner provider client.

Resolved versions observed from project manifests and `dotnet list package --include-transitive`:

| Component | Resolved version |
|---|---|
| Target framework | `net10.0` |
| .NET SDK | `11.0.100` (`global.json`, `latestPatch`) |
| OpenAI SDK | `2.14.0` |
| System.ClientModel | `1.16.0` in WebAPI/test graph; `1.15.0` in isolated AI.OpenAI graph |
| Microsoft.Extensions.AI.Abstractions | `11.0.1` |
| Microsoft.Agents.AI / `.OpenAI` / `.Workflows` | `1.28.0` |
| Microsoft.Agents.AI.DevUI / `.Hosting` | `1.13.0-preview.260703.1` |
| Microsoft.Agents.AI.Hosting.OpenAI | `1.13.0-alpha.260703.1` |
| Microsoft.Testing.Platform | `2.5.3` (transitive; selected by `global.json`) |
| Microsoft.NET.Test.Sdk / xunit.v3 | `18.12.0` / `4.0.4` |
| xunit.runner.visualstudio | `4.0.2` |

Existing package versions did not change in tracked manifests. The new provider adapter project adds the isolated OpenAI SDK reference; project references wire it into WebAPI. No unauthorized package upgrade was found.

## Behavior and deterministic evidence

Direct decorator tests use `SyntheticOpenAIResponseHandler`, which captures the request and returns only queued local JSON/SSE. Request assertions check all three serialized fields. Direct tests reject caller-supplied model changes and `RawRepresentationFactory` and verify the original `ChatOptions` remain unmodified. Integration tests inject that transport into actual WebAPI composition for CTO, SRE, SoftwareEngineer, and QAEngineer; MAF tests verify direct agent execution, structured `response_format`, both requests in a tool loop, and every request in the four-stage workflow.

Nonstreaming response tests exercise default/Standard, priority/Fast, fast/Fast, unsupported `flex`, and missing tier. Synthetic streaming tests exercise repeated identical and conflicting tier values. Generic usage-tracker tests cover blank/missing tier, conflicts, early abandonment, failure, cancellation, token counts, execution/assignment correlation, and lifecycle statuses. The full current suite passes. Provider-SDK SSE cases for missing/unsupported tier and failure/cancellation/early consumer termination remain untested. The existing rejecting `ExternalProviderRequestGuard` remains in synthetic application hosts and a test confirms the composed client is blocked; synthetic response transport has no outbound forwarding path.

Test configuration clears the application configuration sources and supplies only synthetic values. `ApplicationCompositionTests` checks the resulting test catalog contains the test model, not production GPT-6 Luna prices. Production pricing therefore does not leak into these synthetic hosts.

## Independent financial check

Official references checked on 2026-12-05:

- [GPT-6 Luna model page](https://developers.openai.com/api/docs/models/gpt-6-luna)
- [OpenAI API pricing](https://developers.openai.com/api/docs/pricing)

Standard short-context rates per 1M tokens are **$0.10 input / $0.01 cached input / $0.50 output**. Fast rates are **$0.20 / $0.02 / $1.00**. Checked-in entries match these amounts and use separate IDs: Standard `65ed2e8c-2a81-48d3-82b8-1598e3d811e1`; Fast `4af914ba-e551-489a-87e8-ccfb40bcba32`. For 1,000 input (200 cached) plus 500 output, Standard arithmetic is `$0.000332`; the same usage at Fast rates is `$0.000664`. The target-model Standard test asserts `$0.000332`; generic tier tests assert actual-tier selection and Fast-rate selection.

The official pricing page separately lists cache-write prices (Standard $0.125/1M for 30-minute writes and $0.25/1M for 12-hour writes; Fast twice those rates). This calculator does not collect/prices cache writes. It also excludes long-context prices above 272K, regional/data-residency and private-inference premiums, background windows, batch/flex, tool fees, taxes, discounts, FX, and other dimensions. The entries cap supported input at 272,000 tokens and the calculator rejects larger counts. Entries set `RequiresAdditionalBillingReconciliation=true`; results remain estimates where reconciliation is required. Token-derived amounts are not invoices, conservative bounds, or reservation settlement evidence.

The catalog lookup matches provider/model/tier and selects the latest `EffectiveFrom` not later than usage start. Code checks `VerifiedAt <= ApprovedAt <= EffectiveFrom`; known provider-effective dates must not be later than the organization effective date. Null provider-effective date is allowed and tested. But the checked-in entries omit `EffectiveFrom`, `VerifiedAt`, `ApprovedBy`, `ApprovedAt`, and `ApprovalReference`; the parser requires them. The approval evidence file has blanks and says pending human review. Pricing IDs and synthetic test approval strings are not actual approval evidence. The official current rate pages do not establish a provider historical effective date. With no external metadata overrides, default catalog initialization is incomplete; the README acknowledges this requirement.

## Build and independent test inventory

- Full solution: `dotnet build src\AIOrganizationPlatform.slnx` — **passed; 0 warnings, 0 errors**.
- Configured runner: Microsoft.Testing.Platform via `global.json`.
- Expected minimum: **211** (the supplied 170-case prior baseline plus at least 41 expected new cases).
- `--list-tests` discovery: **226**.
- Full deterministic execution (`dotnet test ... --no-build`): **234 passed; 0 failed; 0 skipped**.
- Execution exceeds the expected minimum by 23. Discovery is eight below execution. The prior 170-case baseline is provided as an aggregate, not a named case manifest; exact baseline case identity and the eight-case discovery/execution difference remain unreconciled. The current entire suite did pass, but the unresolved count/identity reconciliation keeps the acceptance partially open.

No listener was started; no external provider request was transmitted; provider API expenditure was **$0.00**.

## CAT-DEF disposition and final decision

- **CAT-DEF-003 — Resolved for checked-in short-context rates:** Standard and Fast match official published prices. Approval provenance remains open separately.
- **CAT-DEF-004 — Resolved in code/tests, live acceptance unverified:** only Standard is authorized, and the serialized request uses `service_tier=default`; no account request was made.
- **CAT-DEF-005 — Open:** no actual human approval evidence.
- **CAT-DEF-006 — Open:** no provider-effective date is substantiated.
- **CAT-DEF-007 — Resolved for the checked-in pricing target; deployment value unverified:** entries target GPT-6 Luna, but runtime model comes from external configuration. README template default is still `gpt-4o-mini`.
- **CAT-DEF-008 — Partially open:** 234 pass and exceed 211, but 226 discovery and old-baseline identity are unreconciled.

**Final: PARTIALLY PASSED.** Core provider request enforcement, test composition paths, current rates, tier-aware effective pricing, and the complete current deterministic run pass. Human approval/effective-date evidence and the default production catalog metadata are deficient, and test inventory reconciliation remains incomplete. Provider account availability, live tier acceptance, complete billing capture, and invoice reconciliation are not verified. See `evaluation-report.md`, `identified-deficiencies.md`, and `evaluation-results.json` for the full evidence and per-requirement details.