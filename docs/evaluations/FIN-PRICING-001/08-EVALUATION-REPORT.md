# FIN-PRICING-001 — Evaluation Report

**Repository:** `kryptonian001/ai-organization-platform`  
**Tracking issue:** #107  
**Parent:** #19  
**Milestone:** M0  
**Assessment date:** 2026-12-12

## Overall disposition

**Partial.**

Core pricing and model claims are verified against authoritative current OpenAI documentation. Cancellation and failed-request billing, exact historical effective dates, Chat Completions 12h write/native metadata, alias snapshot stability, and provider invoice reconciliation remain unresolved. Repository source/tests remain unchanged.

## Research disposition

| Disposition | Count/requirements | Summary |
|---|---|---|
| Verified | PRC-001 exact identity/partially model snapshot caveats, PRC-002, PRC-003, PRC-005, PRC-006, PRC-007, PRC-008, PRC-010, PRC-019, PRC-020 | Authoritative official pages confirm values and behavior |
| Partially Verified | PRC-001 alias/snapshot, PRC-004 12h Chat applicability, PRC-009, PRC-013, PRC-014 metadata, PRC-019 region support detail | Public evidence exists, but SDK/native or historical behavior lacks final confirmation |
| Contradicted | Cache write additive hypothesis; 272K as total context or estimate bound; separate reasoning charge | Official evidence replaces these hypotheses |
| Unverified | PRC-011 universal failed billing, PRC-012 cancellation billing, historical recalculation and invoice semantics | No authoritative public guarantee or authenticated provider data was available |
| Blocked | Authenticated usage, provider invoice, provider request metadata | Explicitly prohibited by assignment |
| Not Applicable | Production reservation implementation and API migration | Unauthorized for this task |

## Confirmed pricing changes

- No source/configuration change was made.
- Confirmed Luna short Standard: ordinary $0.10, cached $0.01, 30m write $0.125, output $0.50.
- Confirmed Luna long Standard threshold >272,000 input: ordinary $0.20, cached $0.02, 30m write $0.25, output $0.75.
- 12h write confirmed at $0.25 short/$0.50 long Standard; 2.5x ordinary in official prompt-caching guidance.
- Fast confirmed at 2x Luna applicable Standard rates.
- Batch and Flex confirmed at 50% Luna Standard rates.
- Regional 10% uplift confirmed for eligible releases from March 5, 2026.
- Cache writes replace ordinary input for affected tokens and must not be added separately.
- Reasoning output is included in `OutputTokenCount` and billed at output rate.

## Financial calculation deficiencies

1. Catalog supports only flat ordinary/cached/output, not context bands, cache-write categories or region.
2. Request bound calculator uses estimated input and no cache-write/long-context/region modifier.
3. Usage calculator lacks cache-write and reasoning counts and can price missing cached usage as ordinary.
4. Unknown cost statuses do not exist; missing usage is partly Estimated/Incomplete rather than pending/unknown exposure.
5. Request and usage contracts lack provider request IDs, cache retention, pricing snapshot and provider-reported expenditure.
6. Streaming ambiguous usage is cleared rather than retained as explicit unknown/pending exposure.
7. The existing calculator does not preserve a provider-independent/reconciled provider price snapshot per transaction.

## SDK metadata limitations

- Native/exposed: input, output, total, cached reads, reasoning details, model ID and streaming usage.
- Native but not fully exposed in repository: reasoning count, actual tier and raw transport metadata.
- Missing: cache-write and 30m/12h category fields in the repository contract; request IDs; cache retention category; provider-reported expenditure.
- Custom required: pipeline/header capture, cache write/TTL mapping, actual tier normalization, regional endpoint capture and provider invoice reconciliation.

## Proposed implementation changes

- Extend `ModelPricing`, `TokenUsageRecord`, `UsageCostRecord`, and `UsageCostStatus` with optional fields/appended values.
- Add context-band, cache-write, alias, region and provider-effective date lookup.
- Extend usage and request-cost calculators with checked category and decimal validation.
- Add pending/unknown/known-zero/provider-reported statuses and reconciliation totals.
- Preserve existing public/port contracts via optional fields and overload compatibility.
- Do not modify `appsettings.json`, source, tests, dependencies or interlock in this assessment.

## Required owner approvals

1. Confirm use of long-context and cache-write catalog values.
2. Confirm 12h cache retention in retained Chat Completions scope.
3. Confirm regional premium activation and endpoint support.
4. Approve unknown/pending cost and configurable reservation/safety headroom policies.
5. Approve provider request-ID/header capture and custom usage adapters.
6. Approve next implementation task and test changes.

## Build and regression evidence

| Item | Result |
|---|---|
| Restore command | Passed; all projects up to date |
| Build command | Passed |
| Build errors | 0 |
| Build warnings | 33 existing analyzer warnings; no build errors |
| Executed tests | 748 |
| Passed tests | 748 |
| Failed tests | 0 |
| Skipped tests | 0 |
| Accepted baseline | 748 passed | Preserved |
| CI regression comparator | Not run |
| Network isolation claim | Not established in this task |

## External provider activity

- External provider inference requests: 0
- Authenticated OpenAI API requests: 0
- External provider API expenditure: $0.00
- Public documentation and NuGet package retrieval: 0 inference/API charges

## All generated document paths

1. [01-PROVIDER-PRICING-RESEARCH.md](vscopilot://file?path=E%3A%2Frepos%2Fai-organization-platform%2Fdocs%2Fevaluations%2FFIN-PRICING-001%2F01-PROVIDER-PRICING-RESEARCH.md)
2. [02-BILLING-SEMANTICS-MATRIX.md](vscopilot://file?path=E%3A%2Frepos%2Fai-organization-platform%2Fdocs%2Fevaluations%2FFIN-PRICING-001%2F02-BILLING-SEMANTICS-MATRIX.md)
3. [03-SDK-CAPABILITY-ASSESSMENT.md](vscopilot://file?path=E%3A%2Frepos%2Fai-organization-platform%2Fdocs%2Fevaluations%2FFIN-PRICING-001%2F03-SDK-CAPABILITY-ASSESSMENT.md)
4. [04-REPOSITORY-IMPACT-ASSESSMENT.md](vscopilot://file?path=E%3A%2Frepos%2Fai-organization-platform%2Fdocs%2Fevaluations%2FFIN-PRICING-001%2F04-REPOSITORY-IMPACT-ASSESSMENT.md)
5. [05-FINANCIAL-CALCULATION-SPECIFICATION.md](vscopilot://file?path=E%3A%2Frepos%2Fai-organization-platform%2Fdocs%2Fevaluations%2FFIN-PRICING-001%2F05-FINANCIAL-CALCULATION-SPECIFICATION.md)
6. [06-PROPOSED-PRICING-CATALOG.md](vscopilot://file?path=E%3A%2Frepos%2Fai-organization-platform%2Fdocs%2Fevaluations%2FFIN-PRICING-001%2F06-PROPOSED-PRICING-CATALOG.md)
7. [07-IMPLEMENTATION-AND-TEST-PLAN.md](vscopilot://file?path=E%3A%2Frepos%2Fai-organization-platform%2Fdocs%2Fevaluations%2FFIN-PRICING-001%2F07-IMPLEMENTATION-AND-TEST-PLAN.md)
8. [08-EVALUATION-REPORT.md](vscopilot://file?path=E%3A%2Frepos%2Fai-organization-platform%2Fdocs%2Fevaluations%2FFIN-PRICING-001%2F08-EVALUATION-REPORT.md)

## Git and ignored-evidence state

- Initial worktree was clean before documentation creation.
- Final source production changes: none.
- Final existing test changes: none.
- Documentation is under `docs/evaluations/` and the `.gitignore` rule `docs/evaluations/*` ignores this directory.
- Force-add commands required:

```powershell
cd E:\repos\ai-organization-platform
git add -f docs/evaluations/FIN-PRICING-001/01-PROVIDER-PRICING-RESEARCH.md
git add -f docs/evaluations/FIN-PRICING-001/02-BILLING-SEMANTICS-MATRIX.md
git add -f docs/evaluations/FIN-PRICING-001/03-SDK-CAPABILITY-ASSESSMENT.md
git add -f docs/evaluations/FIN-PRICING-001/04-REPOSITORY-IMPACT-ASSESSMENT.md
git add -f docs/evaluations/FIN-PRICING-001/05-FINANCIAL-CALCULATION-SPECIFICATION.md
git add -f docs/evaluations/FIN-PRICING-001/06-PROPOSED-PRICING-CATALOG.md
git add -f docs/evaluations/FIN-PRICING-001/07-IMPLEMENTATION-AND-TEST-PLAN.md
git add -f docs/evaluations/FIN-PRICING-001/08-EVALUATION-REPORT.md
```

No commit or push was performed.

## Outstanding risks

- **High:** estimated input ceiling is not a verified provider bound; short context is exactly 272,000 and long context begins at 272,001.
- **High:** failed/cancelled billing semantics lack authoritative evidence.
- **High:** cache-write metadata and 12h category are incomplete through current repository contracts.
- **Medium:** alias/snapshot and provider-effective historical billing dates are unresolved.
- **Medium:** long-context and regional modifiers are absent from current app/catalog/calculator.
- **Medium:** provider hard limit is not instantaneous; configurable headroom remains required.
- **Low for this repository:** hosted tools and unrelated provider products are excluded by transport scope.

## Final recommended next task

Create an implementation task for a financial usage/reconciliation model that first extends contracts and tests, then adds an approved catalog snapshot and usage metadata adapters. Do not activate inference or monetary reservations until owner decisions and verified coverage are complete.

Independent architectural acceptance remains with the reviewing architect.
