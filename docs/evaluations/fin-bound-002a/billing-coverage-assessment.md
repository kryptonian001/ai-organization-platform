# FIN-BOUND-002A — Billing coverage assessment

**Assessment date:** 2026-12-10. Public documentation was consulted; no live provider call, account lookup, price change, or approval was made.

## Determination: incomplete; `BillingCoverageVerified` must remain false

The approved catalog is expressly for estimated accounting, not an upper bound. The approval authorizes short-context Standard/Fast rates only and excludes cache writes, long context, regional premiums, tools, taxes, discounts and unsupported billing dimensions. The appsettings entry has `RequiresAdditionalBillingReconciliation=true`. No `RequestCostBoundPolicy` instance is configured. No basis exists to set a future policy's `BillingCoverageVerified` true.

The precise blocker is not a missing multiplication alone: the approved record does not authorize or enumerate all charge categories; input/output maxima, exact per-request counts, permitted processing/region mode, tool modalities, and any provider-level premiums are not all enforced or verified. The current calculator's single maximum-input rate, maximum-output rate, and fixed per-attempt additional cost cannot repair absent evidence or authorizations.

## Catalog and approval evidence

`docs/research/gpt-6-luna-pricing-approval.md:18-20,31-49,65-84` approves GPT-6 Luna Standard and Fast short-context accounting rates, Standard as the only authorized requested tier, no live request and $0.00 expenditure. The approval lists uncached input $0.10/M, cached input $0.01/M, output $0.50/M and a 272,000 “maximum supported input count”. The same document says the catalog excludes cache writes, long-context pricing, regional premiums, tool fees, taxes, discounts, and other unsupported dimensions; it forbids calling those estimates conservative bounds (`:65-76`).

Checked-in Standard config (`src/Agents.WebAPI/appsettings.json:13-29`) uses those three rates, `MaximumSupportedInputTokens=272000`, `BillingProfile=StandardTextTokens`, and `RequiresAdditionalBillingReconciliation=true`. Fast is also present in catalog (`:31-48`) but `OpenAIRuntimeSettings` rejects Fast (`src/Agents.WebAPI/Configuration/OpenAIRuntimeSettings.cs:39-49`). The 272k value is the short/long pricing threshold, not an enforced request maximum.

## Current provider pricing and potential charges

Public provider sources were checked on 2026-12-10. The GPT-6 Luna model page states last updated May 18, 2026; the pricing page has no publication date shown in retrieved content.

| Dimension | Public source says | Bound/exclusion assessment |
|---|---|---|
| Uncached input | Standard short context $0.10/M; long-context input $0.20/M. | Current catalog only has short-context rate. Requires request-level input cap and long-context pricing or an enforceable <=272k exclusion. Neither is currently enforced. |
| Cached input | Standard short $0.01/M; long $0.02/M. | Current catalog has only short rate. Prompt caching is enabled by default for supported models, so cached usage can occur without a caller-controlled switch. |
| Cache writes | Pricing table distinguishes 30-minute and 12-hour writes: short $0.125/M and $0.25/M; long $0.25/M and $0.50/M. | Approved catalog excludes write charges; no option is wired to disable or select bounded cache-write duration. Worst-case token-category rate must be included if not disabled. |
| Output / reasoning | Short output $0.50/M; long $0.75/M. Model supports reasoning. SDK documents `MaxOutputTokenCount` includes visible and (where applicable) reasoning tokens; provider token-counting guide says max output/completion parameters include non-visible generated tokens. | Treat reasoning as part of output count at highest applicable output rate; there is no separate per-reasoning price in the model table. Existing catalog lacks long-context output rate and no cap is currently imposed. |
| Standard / Fast / Flex / Batch | Standard is base. Fast is 2x applicable rates. Flex and Batch are discounted (50% of Standard in pricing tables). | Existing runtime selects `service_tier=default` and rejects requested Fast, but other endpoint/tier paths must be excluded at final transport; Fast catalog inclusion is accounting only. Lower discounts do not raise a conservative maximum. |
| Background windows | Eligible background requests for GPT-6 Luna are discounted 30% (2-hour) or 40% (8-hour) relative to Standard. | Current Chat Completions client does not intentionally enable this. Reject background/continuation modes unless their invocation and billing semantics are included. |
| Regional / data residency / FedRAMP | Model documentation says regional processing adds 10% where available; pricing guide says regional and FedRAMP endpoints add 10% for eligible models. | Current adapter selects default service tier, but deployment endpoint/account configuration is not verified. Must pin the approved endpoint/region or price the premium. |
| Private Inference | Pricing guide says Private Inference incurs a 40% uplift on standard token rates; access via account team. | Account-level availability/configuration is unknown. Explicitly exclude or price it before completeness claim. |
| Built-in tools | GPT-6 Luna page lists Responses tools (web search, file search, image generation, code interpreter, hosted shell, MCP, etc.). Pricing guide lists web-search per-call fee plus search-content tokens and container/shell charges. | Application uses Chat Completions, whose model documentation says built-in tools use Responses; custom local functions do not themselves create the provider's hosted-tool fee. The adapter can recognize `HostedWebSearchTool`, and native paths exist; reject provider-hosted tools and direct Responses/native requests unless priced. |
| Multimodal | Model docs: text/image input, text output. Adapter additionally knows image, audio, PDF, hosted-file representations. | Image token conversion may vary with content/detail; PDFs/files may expand; model pricing page has no dedicated approval for these inputs. Audio/file shapes are unsupported or unverified for this model/endpoint. Reject all non-text until exact count and price coverage are established. |
| Taxes/credits/discounts | Approval expressly excludes taxes and discounts. Provider pricing page states rate discounts/background processing; account taxes are not established in repository evidence. | Discounts reduce nominal spend and do not defeat a max if ignored; taxes or account charges could increase total billed amount. If “cost” means invoice total, tax applicability must be determined or the claim scoped to provider usage charges only. |
| Other endpoint usage | GPT-6 Luna supports Responses and Batch as well as Chat Completions; model page lists numerous unsupported endpoints. | Current keyed SDK chain uses Chat Completions. Other endpoints, account charges, retries, and external custom tools require independent restriction/accounting. |

The current public GPT-6 Luna sources report Standard short/long rates, tier variation, cache write duration, regional and private-inference premiums. They do not prove which options are enabled for this particular account, nor that application-level defaults disable provider/account features.

## Calculator fit

`RequestCostBoundPolicy` has maximum input/output prices and `MaximumAdditionalCostPerAttempt` (`src/Organization.Contracts/Financial/RequestCostBoundPolicy.cs:3-18`). `RequestCostBoundCalculator` applies one input rate, one output rate, and one fixed extra charge for every attempt (`src/Organization.Application/Services/Financial/RequestCostBoundCalculator.cs:120-159`). It rejects incomplete billing coverage (`:75-82`) and the `FinancialCompositionTests` only resolve the calculator (`tests/AgentEvaluationTests/Financial/FinancialCompositionTests.cs:197-212`). It has no price catalog integration that could make the approval complete, no charge category types, and no policy instance at runtime.

A future approved bound can use a maximum rate per input token covering uncached/cached/cache-write, context class, processing tier and eligible endpoint premium, plus a maximum output rate covering all generated/reasoning tokens. Fixed per-tool/attempt charges need separate explicit bounds. Taking a max rate is safe only when each input token belongs to exactly one rate category (provider docs say cache writes charge the input category, not an additive surcharge), multipliers are correctly composed, and every higher-priced path is actually excluded or included. No such pricing/authorization evidence exists today.

## Source URLs and verification

- GPT-6 Luna model (page updated 2026-05-18; checked 2026-12-10): https://developers.openai.com/api/docs/models/gpt-6-luna
- API pricing (no publication date shown; checked 2026-12-10): https://developers.openai.com/api/docs/pricing
- Prompt caching (cache enabled by default and cache writes are a rate category; checked 2026-12-10): https://developers.openai.com/api/docs/guides/prompt-caching
- Function calling and hosted tools (checked 2026-12-10): https://developers.openai.com/api/docs/guides/function-calling
- Approved repository record: `docs/research/gpt-6-luna-pricing-approval.md:18-20,31-49,65-84`.

**Conclusion:** `BillingCoverageVerified=false`. Do not modify or approve the production pricing catalog as part of FIN-BOUND-002A. A successful arithmetic calculation is not permission to spend.
