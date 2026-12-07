# FIN-CATALOG-002 — Identified Deficiencies

**Evaluation date:** 2026-12-05  
**Final determination:** **PARTIALLY PASSED**

## Open and partially open findings

1. **Human approval is not evidenced (CAT-DEF-005 — Open).** `docs/research/gpt-6-luna-pricing-approval.md` has blank verification/approver/approval timestamps and reference and says “Pending human review.” The two pricing IDs in `src/Agents.WebAPI/appsettings.json` are identifiers only. Synthetic `ApprovedBy`/`ApprovalReference` values in test hosts and test data are not actual approvals. The catalog checks that strings and timestamps exist and are chronologically ordered; it does not verify the approver or resolve the reference to evidence.
2. **Provider-effective date is unknown (CAT-DEF-006 — Open).** Neither pricing entry supplies `ProviderEffectiveFrom`; the catalog permits it to be null. The current official pricing pages establish current rates but no historical provider-effective date for these records. Organization `EffectiveFrom` is also absent from checked-in appsettings. Do not treat an organization date or page retrieval date as provider-effective evidence.
3. **Checked-in production pricing is incomplete.** `ModelPricingConfiguration.Load` requires `EffectiveFrom`, `VerifiedAt`, `ApprovedBy`, `ApprovedAt`, and `ApprovalReference`. Neither `gpt-6-luna` entry in `appsettings.json` supplies these values. `Program.cs` eagerly resolves the catalog. Without externally supplied metadata, the checked-in pricing entries cannot satisfy catalog loading; the README explicitly says verified values must be supplied externally. Production startup with those external overrides was not tested.
4. **Provider-stream edge-path coverage is incomplete.** Synthetic OpenAI transport verifies ordinary nonstreaming mappings and streaming repeated/conflicting tiers, but does not exercise missing/unsupported SSE metadata, a provider stream failure/cancellation, or consumer early termination through the provider decorator. Separate mocked usage-tracker tests cover missing values, conflict, cancellation/failure, and incomplete early termination. Those tests do not establish native SDK error-path metadata behavior.
5. **Current MTP inventory mismatch (CAT-DEF-008 — Partially open).** `--list-tests` discovers 226 while the complete run executes 234. All 234 executed cases pass and exceed the 211 expected minimum, but the eight-case difference is not reconciled to named cases. The preceding 170-case baseline is present only as an aggregate historical count; there is no baseline case-ID manifest in the supplied evidence to independently match all 170 to the current run.
6. **Runtime model/tier depend on external configuration.** `OpenAIRuntimeSettings` requires `OpenAI:Model`, `OpenAI:ApiKey`, and `OpenAI:ProcessingTier`; these are not present in the checked-in appsettings. The implementation and synthetic application tests require/enforce Standard, but the actual deployed runtime values cannot be proven from this checkout. `README.md` still mentions `gpt-4o-mini` as a generic template default; that does not prove it is the active deployment model.
7. **Billing is intentionally incomplete.** The token calculator supports standard text input, reported cached-input reads, and output. It does not collect or calculate cache-write duration/tokens (official Standard cache-write rates are $0.125/1M for 30-minute writes and $0.25/1M for 12-hour writes), long-context (>272K) prices, regional/data-residency or private-inference premiums, background windows, batch/flex, tool fees, tax, discounts, or FX. Catalog entries flag additional reconciliation and calculator results remain estimates. No complete invoice or provider ledger reconciliation is established.
8. **Live provider behavior remains untested.** No account availability, successful live request, actual account acceptance of `service_tier=default`, or returned tier behavior was tested. Provider account availability, live tier acceptance, complete billing capture, and invoice reconciliation are explicitly not verified.

## CAT-DEF-003 through CAT-DEF-008

| ID | Status | Independent disposition |
|---|---|---|
| CAT-DEF-003 | **Resolved for checked-in short-context pricing** | Standard values ($0.10/$0.01/$0.50 per million) and Fast values ($0.20/$0.02/$1.00) match the official GPT-6 Luna pages. Effective/approval provenance remains separately open. |
| CAT-DEF-004 | **Resolved in code and deterministic tests; live behavior unverified** | `OpenAI:ProcessingTier` is required and only Standard is authorized; the adapter emits `service_tier=default`; serialized direct and actual-composition tests assert it. This is not proof of account acceptance. |
| CAT-DEF-005 | **Open** | No human approval evidence. The approval file is pending/blank; synthetic test fields do not count. |
| CAT-DEF-006 | **Open** | Provider-effective date is unknown and omitted; no source verifies an effective date. |
| CAT-DEF-007 | **Resolved for the pricing target; deployment value unverified** | Checked-in pricing entries target `gpt-6-luna`, not the previously deprecated `gpt-4o-mini`. Runtime model is externally required and unavailable in checked-in config, so deployed value cannot be proven; the README's generic template default is stale. |
| CAT-DEF-008 | **Partially open** | Full run is 234 passed (above expected minimum 211), but discovery is 226 and the 8-case difference and exact old-baseline membership are unreconciled. |

## Financial use boundary

The calculator's number is a token-derived estimate/calculation under a pricing definition, not an invoice, conservative upper bound on spending, reservation settlement evidence, or a complete provider charge. Keep cache-write and other excluded dimensions visible to consumers until billing capture and reconciliation are implemented and independently verified.

## Evaluation guardrails observed

No source/test/dependency/configuration files were modified. No live listener or provider request was made; external provider API expenditure was $0.00. FIN-LEDGER-001 and later tasks were not implemented.