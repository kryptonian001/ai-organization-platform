# FIN-CATALOG-001 — Identified Deficiencies and Boundaries

This document reflects the final read-only evaluation and Task 6 completion determination on 2026-12-05: **PARTIALLY PASSED**. The previous 115-case result is retained in `evaluation-results.json` as historical evidence; current execution was 170 passed, with one execution unreconciled against the expected inventory of 169 and discovery of 162. No source, test, dependency, or application-configuration changes were made.

## Current pricing and lifecycle findings

1. **Configured price is processing-tier ambiguous and does not match Standard rates.** `src/Agents.WebAPI/appsettings.json` records $0.25 input / $0.125 cached input / $1.00 output per million tokens for OpenAI `gpt-4o-mini`. The authoritative OpenAI page lists those values under Fast processing; Standard is $0.15 / $0.075 / $0.60. The pricing contract has no processing-tier field and `BillingProfile: StandardTextTokens` is not a service-tier selector. No explicit Fast-tier selection was found in the production client construction. The effective applicable tier and correctness of this configured price therefore remain unverified.
2. **The configured model is deprecated.** OpenAI's model page marks GPT-4o mini deprecated; the deprecations page lists shutdown of `gpt-4o-mini-2024-07-18` on 2027-01-14 and recommends `gpt-6-luna`. `gpt-4o-mini` remains the repository pricing model and README default. Actual deployment overrides to `OpenAI:Model` were not available for inspection.
3. **Price effective date and human approval are unsubstantiated.** `EffectiveFrom` and `VerifiedAt` are set by the organization to `2026-12-05T00:00:00Z`; the provider's current pricing page does not establish that historical effective date. No human approval record was found. The UUID `8e94d694-4937-4b98-b743-b3a75d41d85e` identifies the entry but is not approval evidence.
4. **Price provenance is not independently enforced.** The configuration parser requires a source-reference string but does not verify its content against OpenAI or retain an immutable evidence snapshot.
5. **No durable accounting or exactly-once behavior.** Calculation returns a record without persisting or reserving a charge. Repeated calculation tests establish repeatable identity/amount/status for identical input, not single posting or survival across restarts.
6. **No budget enforcement, atomic reservations, or provider invoice reconciliation.** None is implemented or evidenced.
7. **Incomplete usage can remain unobservable.** Null required input/output counts produce a null amount; missing cached count is estimated at the standard input rate. Failed, cancelled, or incomplete requests with numeric counts are marked estimated but the reported counts may still be partial. A numeric zero default cannot be distinguished from actual zero consumption.
8. **Billing scope is token-only.** Rates model standard input, optional cached input, and output tokens per million in USD. Processing tier, multimodal modality-specific pricing, batch, region/private-inference uplift, tool/request charges, taxes, fees, discounts, and FX are not modeled. No invoice-rounding or reconciliation policy is defined.
9. **Pricing audit snapshot is incomplete.** Cost records carry `PricingId` but not selected `EffectiveFrom`, rate values, source reference, or a full pricing snapshot. The in-memory catalog is not a durable audit record.

## Resolutions verified in this evaluation

- **CAT-DEF-001 — resolved in the three inspected integration hosts.** `SyntheticIntegrationTestHost.Configure` clears inherited configuration sources and adds only synthetic in-memory settings. The regression composition assertion verifies that production `gpt-4o-mini` pricing is absent. Current full suite passed.
- **CAT-DEF-002 — resolved for the injected OpenAI transport path.** `Program.cs` constructs `ChatClient` with DI-resolved `OpenAIClientOptions`; each of the three `WebApplicationFactory<Program>` hosts installs a rejecting HTTP transport. The regression test exercises the production-composed client and observes rejection. The in-process workflow and financial HTTP tests passed. This is not a process-wide network sandbox and does not block unrelated direct networking code.
- The financial HTTP tests now verify actual JSON serialization, including absence of obsolete `CompleteCostTotal`, and verify Production endpoint isolation after seeding an existing usage record. The previous endpoint/DI HTTP-test gap is therefore resolved for these behaviors.

## Registered remaining deficiencies

| ID | Status | Finding |
|---|---|---|
| CAT-DEF-003 | Open | Configured rates match Fast rather than Standard pricing. |
| CAT-DEF-004 | Open | Processing tier is not explicitly selected or verified. |
| CAT-DEF-005 | Open | Human pricing approval evidence is missing. |
| CAT-DEF-006 | Open | Provider pricing effective date is unsubstantiated. |
| CAT-DEF-007 | Open | Configured model is deprecated. |
| CAT-DEF-008 | Open | One of 170 executed tests remains unreconciled against the expected inventory of 169. |

**Proposed corrective task:** **FIN-CATALOG-002 — Provider Pricing and Processing Tier Alignment.** This is a proposed follow-up only; implementation of FIN-CATALOG-002 and FIN-LEDGER-001 was not started.

## Verification and boundary

- Full solution build: succeeded, 0 warnings, 0 errors.
- MTP discovery: 162 listed; expected inventory: 169; execution: 170 passed, 0 failed, 0 skipped (1.598 seconds). One executed case remains unreconciled; discovery is 8 below execution.
- CAT-DEF-001 and CAT-DEF-002: resolved within the scopes documented above. CAT-DEF-003 through CAT-DEF-008 remain open as registered above.
- Final completion determination: **PARTIALLY PASSED**.
- External provider requests transmitted: **0**. External API expenditure: **$0.00**.
- Proposed follow-up: **FIN-CATALOG-002 — Provider Pricing and Processing Tier Alignment**. Neither FIN-CATALOG-002 nor FIN-LEDGER-001 implementation was started.
- These results do not make calculated amounts provider invoices or establish complete usage capture, durable financial state, exact-once treatment, budget enforcement, or production pricing approval.
