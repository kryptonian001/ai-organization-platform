# FIN-PRICING-002D-R2 - Pricing Provenance Architectural Review

## Scope and conclusion

This is the read-only R1-SRC-001 investigation at reviewed starting commit `be0a9db3c388734b1a76b5802f495aff4f395c75`. No production code, pricing configuration, interface, or test was changed to address this finding. The separate authorized retention fix does not alter pricing resolution or the cost formula. Source line references below use the reviewed starting commit where those files were modified only by the retention fix.

**Recommended disposition: Remediate (recommendation only; not implemented).** The production composition has one evidence-aware calculator, but neither the public result type nor the recorder/aggregator makes that provenance exclusive or verifiable. A caller can create or copy a structurally valid calculated record with a nonexistent/unrelated pricing ID and internally consistent but incorrect amounts; the recorder accepts it and the aggregator can include it. This is demonstrated by source inspection, not an observed external exploit. Current endpoints do not accept caller-supplied financial amounts, and current production code writes through the trusted runtime path; the residual is an in-process trust-boundary and accounting-integrity risk.

## Evidence and source excerpts

| Ref | Repository source and inspected member | Excerpt and significance |
|---|---|---|
| P1 | `src/Organization.Application/Services/Financial/ActualUsageCostCalculator.cs`, `Calculate` 184-218, 222-270; `CreateRecord` 443-487 | `pricingCatalog.Resolve(new ModelPricingQuery(... usage.StartedAt, PricingPurpose.Execution))`; the returned `snapshot` supplies category rates, and checked decimal calculations populate category amounts and total. `CreateRecord` persists `snapshot?.PricingId`, currency, region, profile and pricing tier. This is the authoritative production calculation path. |
| P2 || P2 | `src/Organization.Infrastructure/Financial/InMemoryModelPricingCatalog.cs`, `Resolve` 159-198 and `ValidateSnapshot` 200-261; `IModelPricingCatalog.cs` 18-22 | Resolution filters exact provider/model/tier/region/currency, effective interval and input-context band; execution rejects unauthorized tier/region/snapshot states. `FindSnapshot` exists but its interface comment says lookup by ID is not execution authorization. |
| P3 | `src/Organization.Application/Services/Financial/FinancialUsageCostRecordValidator.cs`, `TryValidate` 49-143 and `HasCompleteBillingEvidence` 145-210 | Calculated/known-zero records require non-null pricing ID and supported evidence, and category amounts must sum to total. There is no catalog dependency, `FindSnapshot` call, rate lookup, or recomputation from a snapshot. |
| P4 | `src/Organization.Contracts/Financial/UsageCostRecord.cs`, positional record 13-57 and structural equivalence 59-98 | `public sealed record UsageCostRecord(...)` is publicly constructible; generated init properties support `with` copies. Collection evidence is defensively copied, but monetary amounts and PricingId remain copyable/reassignable. Equivalence compares those fields; it does not prove them. |
| P5 | `src/Organization.Infrastructure/Usage/InMemoryUsageRecorder.cs`, `RecordFinancial` 32-55 | Insertion checks non-null and non-empty RequestId, then stores the first record; it does not call `TryValidate` or resolve pricing. |
| P6 | `src/Organization.Application/Services/Financial/UsageCostAggregator.cs`, overloads 68-94, usage-aware consumption 125-165, normalization 282-297 | Consumption calls `MatchesUsage` on the usage-aware path or `TryValidate` in `NormalizeRecord`. Those checks enforce structure/evidence/correlation, not pricing-rate provenance. |
| P7 | `src/Agents.Runtime/Middleware/UsageTrackingChatClient.cs`, `RecordUsage` 436-458 | Production middleware invokes the injected actual calculator, then `MatchesUsage`, then `RecordFinancial`; this enforces correlation and shared invariants on the current production write path. |
| P8 | `src/Agents.WebAPI/Program.cs` 124-193, 239-242; `DevelopmentEndpointExtension.cs` 16-45 | DI registers one in-memory recorder and `ActualUsageCostCalculator`; the endpoint reads a snapshot and aggregates with recorded usage. Development endpoints are mapped only in Development. |
| P9 | `src/Agents.WebAPI/Configuration/ApprovedPricingScheduleValidator.cs` 16-46; `appsettings.json` 54-100 | The approved schedule is independently constrained to exact short/long Standard bands and rates. These configuration controls protect the catalog input, not a record later submitted with an arbitrary PricingId or amount. |

Relevant source excerpts:

```csharp
var resolution = pricingCatalog.Resolve(new ModelPricingQuery(
    usage.Provider, usage.ActualModel, usage.ActualProcessingTier,
    usage.PricingRegion, usage.Currency, input, usage.StartedAt,
    PricingPurpose.Execution));
```

`ActualUsageCostCalculator.cs:184-192` uses the request's reported dimensions and occurrence time. After a Found result, `:251-270` computes the amounts from the selected snapshot rates.

```csharp
var categoryTotal = cost.InputCost.Value + cost.CachedInputCost.Value +
                    cost.CacheWriteCost.Value + cost.OutputCost.Value;
if (categoryTotal != cost.TotalCost.Value) ...
```

`FinancialUsageCostRecordValidator.cs:81-105` checks arithmetic consistency and status/amount shape. It does not check whether each amount equals the approved snapshot formula.

## Financial record creation and construction (questions 1-5)

1. Production constructors: `ActualUsageCostCalculator.CreateRecord` creates actual/known-zero results (`ActualUsageCostCalculator.cs:443-487`); legacy `UsageCostCalculator.Calculate` creates only `Estimated` results for numeric values (`UsageCostCalculator.cs:187-261`); `UsageCostAggregator.CreateUnresolved` creates non-priced unresolved records (`UsageCostAggregator.cs:299-321`). Other `new UsageCostRecord` occurrences are test code.
2. In current production logic, only the actual calculator returns `Calculated` or `KnownZero`; the legacy calculator's numeric path sets `UsageCostStatus.Estimated` at `UsageCostCalculator.cs:241-261`.
3. No. The production composition injects the actual calculator into middleware (`Program.cs:103-106`), but construction is not restricted to it.
4. No. The public positional record constructor and public init properties allow a caller to independently create a calculated/known-zero record (`UsageCostRecord.cs:13-42`). This is source-established; no hostile or external caller was observed.
5. Yes. Record `with` expressions can alter monetary properties or PricingId while retaining all other fields. Structural equivalence detects a difference between two stored submissions, but it does not make the first copy authentic (`UsageCostRecord.cs:59-97`).

## Pricing provenance (questions 6-12)

6. The authoritative snapshot for normal execution is resolved by `ActualUsageCostCalculator.Calculate` through `IModelPricingCatalog.Resolve` (`ActualUsageCostCalculator.cs:184-218`; interface `IModelPricingCatalog.cs:18-22`).
7. Resolution verifies exact provider, reported model, actual processing tier, pricing region and currency; effective time is `[EffectiveFrom, EffectiveUntil)`; input token count must be within the matching context band (`InMemoryModelPricingCatalog.cs:159-198`). Snapshot admission validates rate/profile/authorization/provenance fields (`:200-261`). The resolver does not independently validate the final `UsageCostRecord` later.
8. The calculator computes ordinary input, cached input, eligible 30-minute cache writes and output from the resolved snapshot, using checked decimal arithmetic (`ActualUsageCostCalculator.cs:222-270`).
9. Yes, in the trusted path: PricingId, currency, region, billing profile and pricing tier are copied from the snapshot (`ActualUsageCostCalculator.cs:455-487`).
10. Yes. The validator requires only `PricingId is not null` (`FinancialUsageCostRecordValidator.cs:68-78`); it does not reject Guid.Empty or look up a snapshot. Thus a nonexistent ID is not rejected by that validator.
11. Yes. A different existing ID is equally unchecked; neither the validator nor aggregator compares the ID to the catalog snapshot.
12. Yes. Internally consistent amounts that are inflated or understated can pass if nonnegative, category sums equal total, status agrees with the total, and billing evidence is structurally valid (`FinancialUsageCostRecordValidator.cs:61-105, 145-210`).

The approved execution schedule was checked and was not changed. `ApprovedPricingScheduleValidator.cs:16-46` requires exactly two Standard, Global, USD execution-approved bands: short-context rates per million tokens are input $0.10, cached input $0.01, 30-minute write $0.125, output $0.50; long-context rates are $0.20, $0.02, $0.25, and $0.75. The same values appear in `appsettings.json:54-100`. This confirms configured rates, not provider invoice behavior.

## Trust boundaries (questions 13-20)

13. The only production call to `RecordFinancial` found under `src/` is `UsageTrackingChatClient.RecordUsage` (`UsageTrackingChatClient.cs:452`).
14. Yes, at the API/source level: `IFinancialUsageRecorder.RecordFinancial(UsageCostRecord)` is public (`IFinancialUsageRecorder.cs:12-20`), DI exposes it, and record construction is public. An in-process caller can bypass the runtime calculator. No public HTTP endpoint accepts financial records or amounts.
15. Runtime verifies usage/result identity and evidence correlation with `MatchesUsage` before writing (`UsageTrackingChatClient.cs:443-452`; validator `:8-47`). This is correlation and structural validation, not a proof of which snapshot/rates produced the amounts.
16. No. The recorder enforces RequestId presence, atomic first-writer insertion and duplicate/conflict detection only (`InMemoryUsageRecorder.cs:32-55`).
17. Partly. The aggregator validates evidence, status, category consistency and, when usage is supplied, correlation. It does not resolve PricingId or recalculate rates (`UsageCostAggregator.cs:125-164, 282-297`).
18. No endpoint accepting financial bodies/amounts was found. The only financial endpoint is GET `/test/usage/{executionId}/cost`; it is Development-only (`DevelopmentEndpointExtension.cs:16-45`; `Program.cs:239-242`).
19. No current agent tool or extensibility component in `src/` calls `IFinancialUsageRecorder`; a future in-process tool could do so if given the service, which is not the current implementation.
20. The current production writer is constrained by composition and code convention, not by an unforgeable record type or recorder authorization. Aggregation checks are enforced at consumption but do not prove pricing provenance.

## Architectural sufficiency (questions 21-25)

21. There is one authoritative actual-cost calculation path in current production composition, but it is not an exclusive construction boundary.
22. No. A calculated record can be independently constructed or copied, and accepted amounts are not bound to a snapshot by the record contract.
23. Recomputing all rates/formula inside the shared structural validator would duplicate calculation business logic and risks divergence. The validator's current category arithmetic is valuable and should remain, but it cannot certify provenance by itself.
24. Yes. A stronger application-level result/recording boundary can bind a record to the calculator's verified snapshot without duplicating monetary calculations. Keep public display/serialization contracts separate from the trusted write input; use a construction-restricted calculation result or application service that owns both calculator output and recorder submission. The exact design requires separate authorization and deterministic tests.
25. The recommended disposition is Remediate before the result is treated as provenance-authenticated accounting. Current production use is local and its sole writer is the calculator middleware, which limits immediate exposure; it does not remove the ability of another in-process caller to submit a false-but-consistent calculated record.

## Required scenario analysis

| Scenario | Disposition under current source | Evidence class / test coverage |
|---|---|---|
| Correct calculator result and correct snapshot | Normal path resolves a unique authorized snapshot, computes rates and preserves its ID. | Source-established; `COST_001_CompleteShortContextProducesCalculatedRecord` asserts category amounts/total (`ActualUsageCostCalculatorTests.cs:22-33`); `COST_009_SelectedImmutablePricingSnapshotIdentityIsRetained` asserts selected ID (`:171-181`). |
| Nonexistent PricingId | Not rejected by shared validator/aggregator if other invariants hold. | Source-established hypothetical; no specific test. |
| Unrelated existing PricingId | Not compared to resolved snapshot; can pass. | Source-established hypothetical; no specific test. |
| One category changed while total is unchanged | Rejected if the category sum no longer equals total. | Existing `COST_R1_InconsistentMonetaryCategoriesAreExcludedFromTotals` (`UsageCostAggregationTests.cs:352-362`). |
| Categories and total changed consistently but disagree with snapshot rates | Accepted by structural validator; no rate lookup/recomputation. | Source-established hypothetical; no test for altered rates. |
| Internally consistent inflated or understated amounts | Accepted if all structural/evidence rules pass. | Source-established hypothetical; no specific test. |
| Calculated record copied with altered amount | Public `with` copy is possible. If submitted as first item, structural validation can accept it; if submitted after an existing different item, recorder reports conflict and the usage-aware aggregate makes it unresolved. | Source-established; conflict/duplicate tests exist (`UsageCostAggregationTests.cs:308-332`), but not an altered-rate acceptance test. |
| Correct result attached to a different usage identity/evidence | Mismatched identity/evidence is rejected by `MatchesUsage`; amounts are nulled in unresolved projection. | Source-established and tested by `COST_R1_CoverageRejectsFinancialIdentityMismatch` (`UsageCostAggregationTests.cs:386-398`). A fabricated usage record with the same copied identities is outside what correlation alone can detect. |
| Independently constructed calculated record | Public construction is possible; recorder accepts any non-empty RequestId; cost-only aggregator normalizes only structural invariants, and usage-aware aggregation accepts a correlated structurally valid result. | Source-established. Existing tests directly build calculated fixture records (`UsageCostAggregationTests.cs:418-452`); no dedicated test claims such a record's rates are genuine. |

No scenario above is presented as an observed exploit. There is no externally reachable financial write endpoint in current code. The key missing protection is provenance enforcement for internal callers and future consumers.

## Existing evidence, uncertainty, and recommendation

Pricing resolution, approved schedule validation, correct calculation, snapshot-ID retention, usage mismatch rejection and structural category mismatch are covered by source and deterministic tests cited above. There is no existing deterministic test that submits a fully correlated fabricated calculated record with a nonexistent/unrelated snapshot ID or altered but internally consistent rates and proves it is rejected; source inspection shows no such rejection exists.

Proposed verification if remediation is separately authorized: independently constructed and copied records with nonexistent/foreign IDs; changed rates with both inconsistent and internally consistent totals; tampered pricing dimensions; mismatched usage; known-zero and unpriced evidence preservation; and successful authentic calculator submissions. Verify the approved catalog remains the sole rate authority and do not add a second pricing formula to the structural validator.

Existing reusable abstractions are `IActualUsageCostCalculator`, `IModelPricingCatalog`, `ModelPricingResolution`, `FinancialUsageCostRecordValidator`, and `IFinancialUsageRecorder`. A construction-restricted application result/recording boundary can reuse these. Estimated AI-assisted effort: **medium, approximately 1-2 focused engineering days**, including contract/API design, composition updates and deterministic boundary tests. This is a planning estimate, not authorization.

Residual limitations remain: in-memory/process-local storage; no invoice reconciliation; no claim that calculated amounts are provider-confirmed charges; synthetic cache-write evidence does not establish official billing behavior; eight partial META items remain unresolved; production inference remains restricted. Independent architectural acceptance is outside this report's authority.
