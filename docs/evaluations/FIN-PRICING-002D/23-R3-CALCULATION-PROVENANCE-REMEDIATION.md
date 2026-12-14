# FIN-PRICING-002D-R3 — Calculation Provenance Remediation

## Scope and starting state

This report records the authorized R3 remediation for findings R1-SRC-001 and R1-SRC-003, plus the financial-only and legacy aggregation bypasses and the original-evidence conflict-ordering issue. The implementation started on branch `feature/FIN-PRICING-002D` at `e9e0121cbadc4800a6105a00528cae243f722f75` with a clean worktree. No branch, pricing schedule, provider integration, recorder, endpoint, or application registration was redesigned.

The current pre-change baseline was re-established: 1,062 discovered test nodes and 1,070 passing deterministic executions, with zero failures and zero skips. The full-solution baseline build succeeded; its warning count was not separately emitted by the Visual Studio build tool. Historical baseline numbers are not substituted for this measurement.

## Root cause

The financial recorder intentionally stores evidence and is not an accounting trust boundary. Structural validation proved category consistency and usage correlation, but it did not prove that the claimed amounts, pricing snapshot, billing profile, or reconciliation state were produced by the authoritative calculator. The evidence-aware aggregator therefore could previously accept a structurally valid but fabricated actual amount. Its financial-only APIs lacked original usage evidence entirely, and normalization/filtering could make originally different candidates look equivalent before duplicate comparison.

## Implementation

`UsageCostAggregator` now has a mandatory `IActualUsageCostCalculator` constructor dependency. For each selected unique usage request, it first rejects duplicate usage, recorder conflict identities, original conflicting financial candidates, missing candidates, and failed structural/correlation validation. A structurally valid `Calculated` or `KnownZero` candidate must also have a non-default calculation timestamp. The aggregator recalculates from the recorded `TokenUsageRecord`, passing the candidate's calculation time, then accepts the *recorded candidate* only when `UsageCostRecord.IsFinanciallyEquivalentTo()` matches the authoritative result. The calculator continues to resolve pricing at `usage.StartedAt`; reporting time does not replace historical effective pricing.

A calculator result that cannot substantiate the claimed actual result is represented as an unresolved, no-money result with an appropriate existing status (including missing, unauthorized, ambiguous, unsupported, invalid, or unknown outcomes). A monetary or attribution mismatch becomes `InvalidUsage`. Every unresolved projection clears all monetary categories and the total while retaining request correlation and relevant usage evidence. The aggregator does not repair or promote candidates, persist verification results, cache recalculations, or catch unexpected calculator failures; operational errors and cancellation propagate, so they cannot result in acceptance of an unverified amount. Equivalent duplicate submissions are recalculated once per aggregation operation.

The financial-only query overload and legacy execution summary preserve their signatures, but structurally valid `Calculated` and `KnownZero` records become `Unknown` with no amount. Estimates remain separately validated and reported as estimates; existing currency grouping remains in force. These APIs always retain incomplete exposure status and cannot represent their actual amounts as trusted subtotals.

For financial-only aggregation, each request group is selected when at least one original candidate matches the query. All original candidates for that selected identity are compared before any normalization. Thus a filter cannot hide an attribution conflict, and normalization cannot erase monetary differences. Unrelated request identities do not enter the result. The usage-aware overload continues to use selected recorded usage as its population and checks all submitted candidates for each selected identity before accepting one.

Original usage, original financial records, recorder contents, conflict identities, and pricing catalog contents are not modified. Verification results are never written back to the recorder.

## Dependency and application path

The production dependency graph remains:

`IModelPricingCatalog` → `ActualUsageCostCalculator` → `IActualUsageCostCalculator` → `UsageCostAggregator` → `IUsageCostAggregator`.

`Program.cs` already registers both calculator and aggregator as singletons; resolving the aggregator now constructs it with the registered authoritative calculator. The development reporting route continues to pass selected usage, the financial snapshot, and recorder conflict IDs to the evidence-aware overload. No production change to `Program.cs` or `DevelopmentEndpointExtension.cs` was required. Source inspection found no other production financial aggregate consumer bypassing this path.

`FinancialUsageCostRecordValidator` remains the shared structural and correlation validator. Its documentation now explicitly states that those checks do not independently establish calculation provenance or pricing authorization. R2's negative-retention checks and calculator behavior were not changed.

## Intentional compatibility changes

Context-free aggregate consumers can no longer treat a constructed or recorder-accepted actual amount as verified. This is intentional and fail-closed. Estimates remain separate; unresolved exposure is never represented by decimal zero. Existing process-local grouping, filtering, correlation, mixed-currency rejection in the legacy summary, and duplicate identity rules are retained.

Predecessor assertions were deliberately updated where they expected context-free `Calculated`/`KnownZero` amounts to contribute: `FIN_AGG_001`, `FIN_AGG_002`, `FIN_AGG_003`, `FIN_AGG_005`, `FIN_AGG_006`, `FIN_AGG_014`, `COST_091`, `COST_092`, `COST_095`/`COST_096`, and `COST_099`. They now assert unresolved actual amounts, preserved estimates, currency behavior, and incomplete exposure. `COST_094` and `COST_R1_CoverageIncludesMissingFinancialRequestWithoutDroppingKnownSubtotal` now use real calculator results against authorized synthetic snapshots so their intent still exercises trusted actual aggregation. Existing endpoint calculated/known-zero fixtures now use the registered real calculator. No test was deleted, skipped, or renamed.

## Modified production files

- `src/Organization.Application/Services/Financial/UsageCostAggregator.cs`
- `src/Organization.Application/Interfaces/Financial/IUsageCostAggregator.cs`
- `src/Organization.Application/Services/Financial/FinancialUsageCostRecordValidator.cs`

## Remaining trust-boundary and predecessor limitations

This establishes calculation provenance relative to the recorded usage and the currently injected authoritative pricing catalog; it is not cryptographic or durable proof. Arbitrary trusted-process code able to fabricate both usage evidence and a matching financial record remains outside this boundary. The recorder remains a process-local evidence store, not a validated-only accounting store. This work does not establish invoice charges, official provider cache-write behavior, durable/cross-instance accounting, or invoice reconciliation. Missing or ambiguous streaming terminal billing evidence remains unresolved; twelve-hour retention remains unauthorized. The eight partial META requirements remain unresolved under the FIN-PRICING-002C acceptance, and the mandatory financial handoff remains in effect. Independent architectural acceptance and human approval are not claimed.
