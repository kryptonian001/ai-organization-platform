# FIN-PRICING-002E — Baseline and consumer inventory

## Starting state

| Item | Observed value |
|---|---|
| Branch | `feature/FIN-PRICING-002E` (already checked out; not recreated) |
| HEAD | `57c8c97d801655f52a7e038c3ff1d4c20f5ac5a9` |
| `origin/main` | `57c8c97d801655f52a7e038c3ff1d4c20f5ac5a9` |
| Branch upstream | `origin/feature/FIN-PRICING-002E` at the same commit |
| Starting worktree | Clean |
| FIN-PRICING-002D | Available and merged in the verified main baseline; accepted implementation `44d83abe129a63b8ae06531c7b1341f78c5443aa` is present |
| .NET SDK | 11.0.101; repository `global.json` requests 11.0.100 with latest-patch roll-forward |
| Target framework | `net10.0` |

The full `28-FINAL-INDEPENDENT-ARCHITECTURAL-ACCEPTANCE.md` handoff was read before implementation. Its separation of actual cost, estimates, and conservative bounds; trust-boundary rules; no-unknown-as-zero rule; owner approval boundaries; no production activation; and all eight partial META limitations are preserved.

The test project uses xUnit v3 4.0.4, xUnit runner 4.0.2, Moq 4.21.0, Microsoft.NET.Test.Sdk 18.12.0, Microsoft.AspNetCore.Mvc.Testing 10.0.0, and Microsoft.Extensions.AI.Abstractions 11.0.1. No dependency manifest or NuGet dependency was changed.

## Executed starting baseline

The repository's deterministic discovery and CTRF procedures were run on the starting commit:

- Discovered: **1,119** test entries.
- Executed: **1,127** CTRF test cases.
- Passed: **1,127**; failed: **0**; skipped: **0**.
- CTRF and discovery evidence retained in the session evidence directory as `FIN-PRICING-002E-baseline/results.json` and `FIN-PRICING-002E-baseline/discovery.json`.

Discovery entries and CTRF execution instances differ because parameterized test rows execute separately. The actual values above, rather than the predecessor's historical counts, are used for regression comparison.

## Production consumer inventory

| API/component | Production use | Classification and disposition |
|---|---|---|
| `IUsageCostCalculator` / `UsageCostCalculator` | Registered in `Program.cs`; no production cost-accounting path calls it. The development cost endpoint uses `IUsageCostAggregator`, which verifies actual results. | Compatibility-only legacy estimate; registration retained. Tests exercise compatibility. |
| `IEstimatedUsageCostCalculator` / `EstimatedUsageCostCalculator` | New singleton registration against the existing `IModelPricingCatalog`. No automatic runtime/endpoint invocation. | Estimated reporting capability; standalone and explicitly invoked. |
| `IActualUsageCostCalculator` / `ActualUsageCostCalculator` | Injected into `UsageTrackingChatClient`; reused by the aggregator to recalculate actual claims. | Actual accounting and provenance verification; unchanged authority. |
| `IRequestCostBoundCalculator` / `RequestCostBoundCalculator` | Existing DI registration; no newly added estimate or runtime fallback consumer. | Conservative request bound authority; separate and unchanged. Existing tests cover its behavior. |
| `IModelPricingCatalog` | Resolved in production composition and injected into actual and modern estimated calculators. | Existing immutable pricing authority reused. Modern estimator calls context-aware `Resolve`, not legacy `Find`. |
| `IUsageCostAggregator` / `UsageCostAggregator` | Used by the development financial reporting endpoint. | Actual accounting/reporting boundary; no modern estimator aggregation wiring added. |
| `UsageCostStatus.Estimated` | Legacy calculator, validator, aggregator, and tests handle the status. Runtime tracking continues to create actual results only. | Estimated reporting; existing estimated subtotals are structurally collected, not provenance-verified. |
| `EstimatedSubtotal` | Produced by existing aggregate/summary code for records already supplied to it. | Legacy-compatible estimated reporting, not a modern verified-estimate subtotal. |
| `RecordFinancial` | `UsageTrackingChatClient` records its actual-calculator result through the existing financial recorder; the in-memory recorder performs conflict handling. | Actual accounting and recording trust boundary; not changed to accept a second estimate for the same request. |

The current production composition does not consume `IUsageCostCalculator` for actual accounting, and modern estimation is not substituted for unresolved actual cost.

## Test-only/inspection consumers

Relevant tests include `UsageCostCalculatorTests` (legacy estimator compatibility), `ActualUsageCostCalculatorTests`, `FinancialCalculationProvenanceTests`, `UsageCostAggregatorTests`, `UsageCostAggregationTests`, `FinancialEndpointTests`, `ActualFinancialApplicationTests`, `FinancialCompositionTests`, `ProcessingTierFinancialTests`, and the new `EstimatedUsageCostCalculatorTests`. Application composition tests resolve the modern estimator through the real WebApplicationFactory and use a blocking synthetic provider handler; the estimate test observes zero outbound provider requests.

No new runtime surface, endpoint, persistent store, recorder, aggregation engine, approved pricing rate, provider authorization, or execution processing-tier authorization was added.
