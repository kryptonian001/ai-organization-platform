# FIN-PRICING-002E — Implementation evaluation report

## Outcome

Implemented a recorded-usage-only, context-aware estimator on `feature/FIN-PRICING-002E`, starting at `57c8c97d801655f52a7e038c3ff1d4c20f5ac5a9` (the verified `origin/main` commit). The starting tree was clean. The accepted FIN-PRICING-002D implementation and handoff were present. No commit, push, merge, issue close, production deployment, or live inference was performed.

## Production inventory

- Added `IEstimatedUsageCostCalculator` and `EstimatedUsageCostCalculator`.
- Added immutable `UsageCostEstimationMetadata` plus structured assumption and coverage enums.
- Added the optional metadata property and financial-equivalence comparison on `UsageCostRecord`.
- Extended structural modern-estimate validation and added deterministic provenance verification to `FinancialUsageCostRecordValidator`.
- Registered the modern estimator against the existing catalog in `Agents.WebAPI/Program.cs`.
- No changes to the actual calculator formula, request-bound calculator, usage recorder, endpoint, price rates, persistence, or provider execution authorization.
- Added estimator and application-composition acceptance tests. No new package dependencies.

## Legacy consumer finding

`IUsageCostCalculator` is registered for compatibility, but no production accounting/reporting request path consumes it. Runtime tracking uses `IActualUsageCostCalculator`; the development cost endpoint uses the actual-verifying aggregator. Existing estimated subtotals are structural only. The modern estimator is not automatically invoked by runtime accounting and does not write a second result to the financial recorder.

## EST-SRC dispositions

| Finding | Disposition |
|---|---|
| EST-SRC-001 — Legacy context-free pricing | Resolved for modern estimates: context-aware snapshot `Resolve` only; no `Find` fallback. |
| EST-SRC-002 — Snapshot-only pricing unavailable to legacy estimator | Resolved in a distinct modern estimator using the existing immutable catalog; the legacy calculator remains compatibility-only. |
| EST-SRC-003 — Incomplete estimation provenance | Resolved for modern estimates with request and organization correlation, original billing/retention evidence, pricing snapshot and time, and structured metadata. |
| EST-SRC-004 — Missing billing categories | Resolved for supported text-token arithmetic; unresolved cache-write, incomplete execution, streaming terminal, and other dimensions are explicit limited coverage or unpriced outcomes. Not invoice-complete. |
| EST-SRC-005 — Unstructured assumptions | Resolved with enum/flags identifiers and supplementary reason text. |
| EST-SRC-006 — Unverified estimate provenance | Resolved as a standalone deterministic recalculation verifier. Aggregate verified-estimate integration remains deferred; existing estimated subtotals are not verified. |
| EST-SRC-007 — Assumed identity conflicts with observed identity | Resolved by keeping requested, observed, and pricing model/tier distinct and recording fallback flags. |

## Acceptance and regression summary

- EST-001–EST-090 traceability: see `05-EST-001-090-TRACEABILITY.md`; each ID has an evidence-backed disposition.
- Starting tests: 1,119 discovered, 1,127 executed and passed, 0 failures, 0 skipped.
- Final tests: 1,131 discovered, 1,139 executed and passed, 0 failures, 0 skipped.
- Comparator: no previously passing identities regressed or disappeared.
- Comparator/baseline-selection script tests: 12 passed.
- Full solution rebuild: 0 errors, 34 warnings (same warning count as accepted predecessor); no new warnings in changed implementation/test files.
- Network-isolated Linux CI: **BLOCKED / not run** because the local environment is Windows and triggering hosted CI would require separately authorized commit/push.
- Provider requests and expenditure: synthetic guard observed zero requests; no live provider use; authorized provider API expenditure $0.00.

## Remaining limits and blockers

The existing `EstimatedSubtotal` can contain structurally valid legacy estimates; it is not provenance-verified. A separately typed verified-estimate aggregate was deliberately deferred rather than expanding aggregation. Unknown cache-write charges and other unsupported dimensions mean the estimate is not a bound. All eight partial predecessor META requirements, synthetic-only cache-write evidence, limited streaming terminal evidence, process-local/non-atomic accounting, absent invoice reconciliation, and no durable persistence remain.

Network-isolated CI, independent architectural/repository verification, and human owner acceptance remain open. Accordingly, this is an implementation evaluation, **not an independent acceptance claim**. Recommendation: proceed to the separately requested independent verification only after the network-isolation blocker is addressed or explicitly accepted by the project owner. No next financial initiative is started.
