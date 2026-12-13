# FIN-PRICING-001 — Proposed Pricing Catalog

**Assessment date:** 2026-12-12

## Status legend

- **Previously approved:** present in `src/Agents.WebAPI/appsettings.json` or predecessor approval evidence.
- **Newly verified:** independently confirmed by official OpenAI pages.
- **Proposed addition:** not yet owner-approved implementation/configuration.
- **Contradicted:** official evidence conflicts with old/incomplete assumption.
- **Unverified:** no authoritative value or metadata found.
- **Owner approval:** required before actual configuration activation.

## GPT-6 Luna authoritative values

| Status | Context | Tier | Input | Cached | 30m write | 12h write | Output | Regional | Source |
|---|---|---|---|---|---|---|---|---|---|
| Previously approved for Standard short | Exactly 272,000 or fewer | Standard | $0.10 | $0.01 | Not represented | Not represented | $0.50 | Global baseline | appsettings entry |
| Previously approved for Fast short | Fast informational only | Fast | $0.20 | $0.02 | Not represented | Not authorized | $1.00 | Not authorized for execution | appsettings entry |
| Owner-approved evaluation value: short | Exactly 272,000 input | Standard | $0.10 | $0.01 | $0.125 | 12h not authorized | $0.50 | Global only | Owner D01-D14 and official pricing/model pages |
| Owner-approved evaluation value: long | 272,001 and above input | Standard | $0.20 | $0.02 | $0.25 | 12h not authorized | $0.75 | Global only | Owner D01-D14 and official pricing/model pages |
| Previously approved for short | <=272,000 | Fast informational only | $0.20 | $0.02 | Not represented | Not authorized | $1.00 | Global only | appsettings entry; owner policies |
| 12h historical/predecessor value | Not authorized | Standard | N/A | N/A | N/A | $0.25 short/$0.50 long | N/A | Not authorized | Official pricing research only; 12h remains excluded by owner policy |
| Fast | Informational only | Fast | 2x applicable Standard | 2x | 2x | 12h not authorized | 2x | Not authorized for execution | Official pricing research |
| Batch | Deferred | Batch | 50% Standard | 50% | 50% | 12h not authorized | 50% | Deferred | Official pricing research |
| Flex | Deferred | Flex | 50% Standard | 50% | 50% | 12h not authorized | 50% | Deferred | Official pricing research |

All values USD per million tokens.

## Contradicted or corrected hypotheses

| Hypothesis | Disposition | Corrected/verified value |
|---|---|---|
| 30m write is additional to ordinary input | Contradicted | Replacement category at $0.125 short/$0.25 long |
| Short cached input is ordinary less cache write | Corrected understanding | Cached read $0.01 and cache write $0.125 are separate mutually exclusive categories |
| Fast short context $0.20/$1.00 | Verified | Matches official table |
| Flex/Batch short $0.05/$0.25 | Verified | 50% of $0.10/$0.50 |
| 272,000 is a short-context upper bound / 272,001 is long | Verified owner policy | Short context includes exactly 272,000 input tokens; long context begins at 272,001 input tokens |
| 272,000 is hard estimated bound | Contradicted for estimate | It is pricing threshold, not a guarantee of actual request token count |
| 12h write only hypothetical | Corrected | Official 12h write rates are $0.25 short/$0.50 long Standard and 2.5x ordinary; Responses selectable |
| Reasoning separate cost | Contradicted | Reasoning tokens are included in output tokens |
| Regional global premium | Contradicted | 10% only for eligible regional processing; not global default |

## Proposed schema additions

The following is illustrative, not a modification to `appsettings.json`:

```json
{
  "PricingId": "<owner-assigned-guid>",
  "Provider": "OpenAI",
  "Model": "gpt-6-luna",
  "Aliases": ["gpt-6-luna"],
  "ProcessingTier": "Standard",
  "Region": "Global",
  "Currency": "USD",
  "ContextBand": {
    "MinimumInputTokensInclusive": 0,
    "MaximumInputTokensExclusive": 272000
  },
  "InputPricePerMillionTokens": 0.10,
  "CachedInputPricePerMillionTokens": 0.01,
  "CacheWritePrices": {
    "30mPerMillionTokens": 0.125,
    "12hPerMillionTokens": 0.25
  },
  "OutputPricePerMillionTokens": 0.50,
  "RegionalPremiumMultiplier": 1.0,
  "BillingProfile": "TextTokensMutuallyExclusiveCategoriesV1",
  "EffectiveFrom": "<owner/provider effective timestamp>",
  "VerifiedAt": "<independent verification timestamp>",
  "SourceReference": "https://developers.openai.com/api/docs/pricing",
  "RequiresAdditionalBillingReconciliation": true,
  "ApprovedBy": "<owner>",
  "ApprovedAt": "<timestamp>",
  "ApprovalReference": "<owner reference>"
}
```

Short context is exactly `0 <= input <= 272000`. Long context starts at `MinimumInputTokensInclusive: 272001`; there is no gap or overlap. Do not encode this threshold as an upper bound on the estimator.

## Catalog compatibility requirements

- Preserve existing `ModelPricing` fields for backward compatibility.
- Add optional/extended fields rather than breaking positional construction.
- Store at least 12 decimal places for monetary values; never prematurely round intermediate calculations; round reservations upward only if quantization is required.
- Use exact model IDs and provider names; no case-insensitive alias fallback unless explicitly cataloged.
- Keep the pricing ID immutable for a transaction snapshot.
- Store source URL and provider effective date separately from organization effective/approval dates.
- Represent 30-minute cache writes as a mutually exclusive category; 12-hour writes remain excluded.
- Represent `UnknownBillingCategory` explicitly and fail closed.
- Represent regional premium as a separate modifier, not hidden in an input rate.
- Store Fast/Batch/Flex records separately, but execution remains blocked outside Standard.
- Never infer a missing 12h or cache-write rate.

## Proposed but unapproved additions

- Long-context Fast/Batch/Flex records.
- Regional multiplier `1.10`.
- Cache 12h write categories in usage metadata.
- Alias snapshots and historical effective windows.
- Provider-reported expenditure reconciliation fields.
- Financial safety margin configuration.

## Owner decisions required

1. Confirm that official pricing values may replace predecessor assumptions in future approved configuration.
2. Approve whether 12h cache-write support is enabled for retained Chat Completions.
3. Approve regional premium activation and endpoint policy.
4. Approve whether Fast catalog data remains informational or runtime pricing only (execution remains Standard-only).
5. Approve 30m/12h/long-context schema and effective-date format.
6. Approve rounding and safety-margin policy.
7. Approve whether missing cache metadata becomes UnknownCost or EstimatedUsageCost.
