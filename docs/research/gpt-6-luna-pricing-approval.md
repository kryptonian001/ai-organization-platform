# GPT-6 Luna — Pricing Review and Approval

## Approval record

- Approval reference: FIN-CATALOG-003-APPROVAL-001
- Approver identity: OWNER-0001
- Approver role: Human CEO
- Approval date: December 6, 2026 (owner's local date)
- Approval recorded (`ApprovedAt`, UTC): `2026-12-07T02:21:26.8985364+00:00`
- Approval status: Approved
- Verification evidence date: December 5, 2026; FIN-CATALOG-002 independent evaluation
- Configuration `VerifiedAt` marker (UTC): `2026-12-06T08:00:00.0000000+00:00` (the migration script's conservative marker, not an observed verification timestamp)
- Provider-effective date: Unknown
- Organization-effective (`EffectiveFrom`, UTC): `2026-12-07T02:21:26.8985364+00:00`

## Human authorization

The human owner explicitly approved the following:

> I approve the GPT-6 Luna Standard and Fast short-context pricing definitions for estimated financial accounting. Standard remains the only authorized requested tier. No live provider calls or API expenditure are authorized.

## Approved provider configuration

- Provider: OpenAI
- Model: gpt-6-luna
- API: Chat Completions
- Authorized requested processing tier: Standard
- Native service_tier: default
- Native reasoning_effort: none

## Approved pricing definitions

All rates are USD per million tokens.

| Billing category | Standard | Fast |
|---|---:|---:|
| Uncached input | 0.10 | 0.20 |
| Cached input | 0.01 | 0.02 |
| Output | 0.50 | 1.00 |

Maximum supported input count: 272,000 tokens.

Standard pricing identifier:

65ed2e8c-2a81-48d3-82b8-1598e3d811e1

Fast pricing identifier:

4af914ba-e551-489a-87e8-ccfb40bcba32

## Pricing sources

- https://developers.openai.com/api/docs/models/gpt-6-luna
- https://developers.openai.com/api/docs/pricing
- docs/evaluations/pricing-tier-alignment/pricing-tier-alignment-evaluation-brief.md

## Provider-effective date determination

The independent evaluation verified the published rates but did not establish the historical date on which the provider introduced them.

ProviderEffectiveFrom shall remain null.

The organization-effective date establishes when these approved pricing definitions become applicable within the organization. It does not represent the provider's historical pricing-effective date.

## Financial limitations

The current calculator excludes cache-write charges, long-context pricing, regional processing premiums, tool fees, taxes, discounts, and other unsupported billing dimensions.

All GPT-6 Luna token-derived cost results must remain classified as estimates.

These estimates must not be represented as:

- Complete provider charges.
- Provider invoices.
- Conservative request-cost upper bounds.
- Financial reservation settlement evidence.

## Authorization restrictions

Fast pricing is approved exclusively for accounting for provider-reported Fast processing.

Fast processing requests are not authorized.

No live provider requests, API expenditure, production deployments, budget modifications, or financial reservation settlements are authorized by this approval.

Authorized external API expenditure: $0.00.