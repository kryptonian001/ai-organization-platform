# FIN-PRICING-001 — Billing Semantics Matrix

**Assessment date:** 2026-12-12

## Verification classifications

`Verified` = authoritative evidence was found. `Partially Verified` = pricing behavior is documented but an SDK/API/reconciliation detail remains unresolved. `Unverified` = no authoritative evidence is sufficient. `Contradicted` = official evidence conflicts with repository/hypothesis evidence. `Not Applicable` = outside retained architecture. `Blocked` = unavailable because authenticated/provider access is prohibited.

| PRC | Requirement | API | Model/tier | Classification | Authoritative evidence / repository evidence | Billing and implementation conclusion |
|---|---|---|---|---|---|---|
| PRC-001 | Exact model ID and aliases/snapshots/actual model | Chat Completions | gpt-6-luna / Standard | Partially Verified | Model page: exact ID `gpt-6-luna`; default snapshot `gpt-6-luna`; no separate dated Luna snapshot listed. API ref lists aliases generally. Repository exact-match configuration and `ChatResponse.ModelId` capture. | Versioned Luna snapshot is unverified. Use actual model when available; otherwise request model as Estimated. Never resolve unknown model to a Luna price silently. |
| PRC-002 | Ordinary Standard uncached input | Chat Completions | Luna / Standard / <=272K | Verified | $0.10/1M official model/pricing | Repository short-context entry matches, but catalog lacks context-band key. |
| PRC-003 | Cached read subset of input | Chat Completions | Luna / Standard | Verified | Prompt caching: `cached_tokens` is included in input and billed at cached rate. Official cached rate $0.01. | `CachedInputTokens <= InputTokens` invariant. Cached read and ordinary input must be disjoint. |
| PRC-004 | 30m/12h cache write categories | Chat/Responses | Luna / Standard | Partially Verified | 30m write $0.125; 12h write $0.25 short; 12h is Responses selectable. Chat reference exposes explicit breakpoints and TTL fields. | 30m is verified. 12h pricing is verified. 12h Chat applicability/native usage remains partial. Default 30m behavior is documented, but repository sends no retention option. |
| PRC-005 | Replacement vs additive cache write | Chat/Responses | Luna / any | Verified | Prompt caching guide: cache writes replace ordinary input for affected tokens; detailed TTL categories sum to cache-write and cached reads exclude writes. | Formula: `ordinary = input - cachedRead - cacheWrite30m - cacheWrite12h`. Do not add ordinary plus cache write for same tokens. |
| PRC-006 | Output | Chat Completions | Luna / Standard / <=272K | Verified | $0.50/1M. SDK OutputTokenCount combines conventional and reasoning output. | Bill `OutputTokenCount` once. Do not add separate reasoning tokens. |
| PRC-007 | Long context threshold/full-request multiplier | Chat/Responses | Luna / all tiers | Verified | Short context includes exactly 272,000 input tokens. Long context begins at 272,001 input; the entire request is at 2x input/cache/1.5x output. Short: $0.10/$0.01/$0.125/$0.50. Long: $0.20/$0.02/$0.25/$0.75. | 16,384 estimator cannot prove exclusion of long context. Add long-context pricing profiles and verified actual-input classification. |
| PRC-008 | Standard/Fast/Flex/Batch | Chat/Responses/Batch | Luna | Verified | Standard base; Fast 2x; Batch/Flex 50%; Fast `service_tier=fast/priority`; Batch/Flex are API modes. | `Fast` must remain unauthorized for execution. Do not equate internal tier with provider tier beyond immutable policy. |
| PRC-009 | Cache retention | Chat/Responses | Luna | Partially Verified | Prompt guide: 30m default; 12h Responses option. Chat API reference shows explicit cache breakpoints and TTL fields. SDK 2.14 usage XML does not expose Chat cache-write details clearly. | Retained validator currently permits only the fixed provider policy fields and rejects unknown options under strict parsing; no 12h request is sent. |
| PRC-010 | Reasoning billing/limit/effort/SDK | Chat/Responses | Luna | Verified for billing and SDK high-level; Partially Verified for effort-to-token bounds | Reasoning guide: reasoning tokens are in output billing and occupy context; SDK XML: `MaxOutputTokenCount` includes reasoning/visible output; `UsageDetails.ReasoningTokenCount` exposed. | Current maximum output 2048 applies to the SDK cap, so no separate reasoning cap is present. Effort can affect actual reasoning count but not a fixed separate rate. |
| PRC-011 | Failed requests | Chat/Responses | Any | Unverified except Flex resource unavailable | Flex resource unavailable is explicitly no charge. Error guide lists auth, validation, spend, 429, 500, overload but no universal cost guarantee. | Pre-transmission: Known zero only if the repository proves no provider call. Auth/validation/rate-limit/server/network: Unknown/Pending unless provider usage or invoice proves zero. |
| PRC-012 | Cancellation | Chat streaming | Luna | Unverified | SDK/official docs establish streaming usage and cancellation mechanics only partially. No authoritative cancellation-billing guarantee found. | Cancellation before/en route/after transmission: no silent zero; classify Unknown/Pending. If usage is complete and provider-confirmed, reconcile; otherwise retain unknown exposure. |
| PRC-013 | Pricing versioning and changes | All | Luna | Partially Verified | Public current model/pricing pages found. Exact provider-effective date not found. No historical recalculation semantics found. | Preserve immutable price snapshot/ID/source/effective window with each transaction. Mark provider recalculation and invoice differences as PendingReconciliation. |
| PRC-014 | SDK metadata support | Chat | Luna / Standard | See SDK document | Native usage: input, output, total, cached, reasoning. Cache-write and actual tier need custom/raw handling. | Repository captures input/output/total/cached/model but omits reasoning, cache-write, provider request ID, cache-retention category, and expenditure. |
| PRC-015 | Pricing catalog compatibility | Repository | Standard/Fast entries | Verified as repository fact | Existing contract has ordinary/cached/output, effective date, tier, model, provider, approval fields. | Lacks context bands, write categories, 12h, regions, aliases, unknown categories, and a transaction snapshot. |
| PRC-016 | Request-cost calculator | Repository | Standard/Fast policy | Verified as repository deficiency | Uses max input/output and additional cost; requires verified limits and coverage. | The actual estimate is not a provider bound. It does not consider long-context, cache-write, regional premium, Fast mismatch, or unknown cache. |
| PRC-017 | Usage-cost calculator | Repository | Actual/request model/tier | Verified as repository deficiency | Handles cached read and ordinary input, but no cache write and no reasoning double-counting metadata. | Could mark unknown cached usage Estimated but currently prices all input ordinary; completed status and missing usage are not fully modeled. |
| PRC-018 | Unknown cost treatment | Repository | All | Verified as repository deficiency | Existing status has missing/invalid/unsupported but no UnknownCost/PendingReconciliation/ProviderReported. | Unknown must retain an exposure or reservation. Numeric 0 is prohibited without KnownZero evidence. |
| PRC-019 | Region/premiums | Chat/Responses | Luna | Verified for premium; Applicability Partially Verified | 10% regional uplift; Luna regional processing documented for AU/IN/JP and EU tier support. FedRAMP 10%. | Repository has no endpoint/premium metadata; no hosted tools in approved model. |
| PRC-020 | Spending limits | Organization/project/API key | All | Verified | Alerts only notify; hard limit is 429; enforcement is not instantaneous and small overage is possible. | Use configurable headroom and never claim instantaneous or guaranteed cap. |

## Failure and cancellation matrix

| Scenario | Repository status currently | Known zero? | Known cost? | Recommended state |
|---|---|---|---|---|
| Request rejected before serialized transport gate | No provider call; usage middleware may not record | Yes, no provider usage but local orchestration cost excluded | No provider token cost | KnownZero for provider token billing; note request processing excluded if not a provider charge |
| Invalid authentication (401) | Exception recorded Failed with no usage | Unverified | Unknown | PendingReconciliation/UnknownExposure |
| Provider validation failure (400) | Exception Failed | Unverified | Unknown | PendingReconciliation/UnknownExposure |
| Rate-limit (429) | Exception Failed | Unverified | Unknown | PendingReconciliation/UnknownExposure unless resource-unavailable Flex explicitly zero |
| Provider server error (500/503) | Exception Failed | Unverified | Unknown | PendingReconciliation/UnknownExposure |
| Network failure before provider receipt | Exception Failed | Blocked/Unverified | Unknown | PendingReconciliation/UnknownExposure |
| Network failure after possible transmission | Exception Failed | Unverified | Unknown | PendingReconciliation/UnknownExposure |
| Provider generated output but final usage missing | Completed/Incomplete with usage missing | Unverified | Unknown | PendingReconciliation/UnknownExposure |
| Cancelled before transmission | Cancelled, no usage likely | Known only if repository proves no transmission | Unknown or known zero | If no transmission proven, KnownZero provider token cost; otherwise PendingReconciliation |
| Cancelled after transmission | Cancelled, partial usage possibly missing | Unverified | Unknown | PendingReconciliation/UnknownExposure |
| Streaming cancellation/partial output | Cancelled/Incomplete; accumulator may clear ambiguous usage | Unverified | Unknown | Retain unknown exposure and no silent 0 |
| Flex resource unavailable 429 | Provider failure | Verified no charge by official Flex guide | Known zero for that resource unavailable response | KnownZero provider billing, but preserve error evidence |

## Streaming aggregation semantics

- OpenAI SDK XML says streaming `Usage` is present only in the final streaming update.
- Repository accumulates in incremental/cumulative/single-report modes. Single-report mode marks multiple usage reports ambiguous and sets usage unknown.
- Ambiguous stream usage must not fall back to 0 or ordinary input. It must become Unknown/Pending until a provider-reconciled usage record is available.
- Partial visible output and missing final usage must not be treated as Completed cost 0.

## Pricing version and tier reconciliation

The repository must preserve requested model/tier, actual model/tier, request time, price snapshot ID, provider-effective window, response/request ID, and provider usage/expenditure fields. `Fast` actual tier can differ from requested; ramp-down can result in `default`/Standard according to official Fast guidance. A request billed by provider should use actual tier only when the response exposes it and that tier has an immutable catalog entry.
