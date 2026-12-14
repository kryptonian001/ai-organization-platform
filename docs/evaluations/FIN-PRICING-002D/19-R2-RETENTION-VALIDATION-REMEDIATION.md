# FIN-PRICING-002D-R2 - Retention Validation Remediation

## Scope and disposition

This report records only the authorized R1-SRC-002 production correction. The branch was `feature/FIN-PRICING-002D` at `be0a9db3c388734b1a76b5802f495aff4f395c75` before editing, with a clean worktree. No branch, pricing schedule, provider metadata extraction, dependency, provider authorization, or production activation change was made. R1-SRC-001 and R1-SRC-003 were investigated separately and remain read-only assignments in documents 20 and 21.

## Root cause

The shared validator's zero-cache-write predicate was equivalent to:

```csharp
pair.Value.Value is not > 0
```

In C#, that accepts negative values, zero, and null. Consequently, a negative retention count could pass when the total cache-write count was zero. In `ActualUsageCostCalculator.Calculate`, missing required counts returned `Unknown` before the later retention-specific validator was reached (`ActualUsageCostCalculator.cs:83-90, 185-188`), so negative retention evidence could escape the applicable validation branch when total cache-write evidence was missing.

## Implementation

- `FinancialUsageCostRecordValidator.HasValidRetentionEvidenceStates` centralizes retention evidence-state validation: enum values must be defined; invalid, inconsistent and unsupported states are rejected; negative values are rejected independently of total cache-write availability; Available requires a non-null value from `VerifiedRawProviderResponse`; non-Available states cannot carry a value. See `src/Organization.Application/Services/Financial/FinancialUsageCostRecordValidator.cs:145-160`.
- `HasCompleteBillingEvidence` invokes that shared check before examining required total counts. It then accepts an empty optional retention dictionary when total cache-write evidence is zero, requires any present zero-total values to be null or explicit zero, and for a positive total requires one available `ThirtyMinutes` category equal to the total (`:162-226`).
- `ActualUsageCostCalculator.Calculate` invokes the shared state validation before any early `Unknown` return (`src/Organization.Application/Services/Financial/ActualUsageCostCalculator.cs:25-36`). Its category validation uses the same check before zero/positive-total rules (`:322-427`). This keeps the calculator and shared consumer validator aligned without making optional retention evidence mandatory when the approved contract permits its absence.

The change follows Guard Clauses, Domain Invariants, Fail-Closed Validation, and Single Source of Truth: evidence-state validity is defined once and checked before any path can use unavailable total evidence as a reason to return early.

## R2-RET verification dispositions

| ID | Scenario and disposition | Deterministic test and decisive assertion |
|---|---|---|
| R2-RET-001 | Negative retention with zero total is InvalidUsage; no amount. | `NegativeRetentionEvidenceIsInvalidRegardlessOfCacheWriteAvailability`, `ActualUsageCostCalculatorTests.cs:518-548`, `[InlineData(0L, 0L)]`; asserts InvalidUsage and null TotalCost. Preserved original zero-total test identity also asserts negative Available evidence is invalid (`:550-569`). |
| R2-RET-002 | Negative retention with positive total is InvalidUsage; no amount. | Same theory, `[InlineData(1L, 1L)]`, `:518-548`; asserts InvalidUsage and null TotalCost. |
| R2-RET-003 | Negative retention with total cache-write evidence Missing is still InvalidUsage, not an early Unknown/calculated result. | Same theory, `[InlineData(null, null)]`; the case explicitly sets CacheWrite status Missing (`:533-542`) and asserts InvalidUsage/null amount (`:544-548`). |
| R2-RET-004 | Explicit zero with verified Available evidence remains valid and is retained as explicit zero. | `ExplicitZeroRetentionEvidenceAndOptionalAbsenceRemainDistinct`, `:571-593`; asserts Calculated, retained value `0L`, and separately an empty dictionary. |
| R2-RET-005 | Optional absence remains supported; empty evidence is not turned into explicit zero. | Same test, `:582-593`; asserts the absent result's retention dictionary is empty and calculation remains supported. |
| R2-RET-006 | Available with a null count is invalid, not explicit zero. | `NullAvailableRetentionEvidenceIsNotConvertedToZero`, `:596-612`; asserts InvalidUsage and null TotalCost. |
| R2-RET-007 | Positive retention count conflicting with zero total is invalid. | `PositiveRetentionEvidenceConflictingWithZeroTotalIsInvalid`, `:614-630`; asserts InvalidUsage and null TotalCost. |
| R2-RET-008 | Supported positive thirty-minute retention remains calculated. | `COST_055_ThirtyMinuteRetentionIsSupportedOnlyWithExplicitEvidence`, `:492-498`; asserts Calculated and the expected 0.001 cache-write amount. |
| R2-RET-009 | Twelve-hour retention remains unauthorized and cannot create a charge. | `COST_056_TwelveHourRetentionIsUnauthorized`, `:501-516`; asserts UnauthorizedPricing and null TotalCost. |
| R2-RET-010 | Thirty-minute category count must equal positive total cache-write count. | `RetentionCategoryCountMustMatchPositiveCacheWriteTotal`, `:632-648`; input total is 2 while category value is 1; asserts InvalidUsage/null TotalCost. |
| R2-RET-011 | Invalid negative retention cannot contribute to aggregate calculated subtotals. | `InvalidRetentionEvidenceCannotContributeToCalculatedAggregateSubtotal`, `UsageCostAggregationTests.cs:364-384`; asserts one invalid, zero calculated, null calculated subtotal and record amount, and incomplete exposure. |
| R2-RET-012 | Shared validator and actual calculator reject the same negative retention state. | `SharedFinancialValidatorRejectsRetentionEvidenceTheCalculatorRejects`, `ActualUsageCostCalculatorTests.cs:650-667`; asserts calculator InvalidUsage and `TryValidate` false. |

The two original parameterized test identities for zero-total negative/Invalid retention evidence were restored after the repository comparator identified their removal. This preserves the R1 passing inventory and adds explicit unavailable-total coverage rather than replacing baseline assertions.

## Build and regression

- Full solution rebuild: `dotnet build src\AIOrganizationPlatform.slnx --no-restore -t:Rebuild -v:minimal` succeeded with zero errors.
- The build emitted 68 warning lines at 34 unique file/line locations (each warning was emitted twice by the solution rebuild). All unique diagnostics were existing xUnit1051/xUnit2031 analyzer warnings in unrelated test locations; none were in either modified production file or either modified test file. The 34 unique-warning count matches the R1 report's baseline count; the warning set was not independently diffed against a retained R1 build log.
- Current discovery: 1,062 test cases. Full deterministic execution (`--seed 12345`): 1,070 passed, 0 failed, 0 skipped.
- The repository comparator `.github/scripts/compare_test_results.py` was run with the independently verified R1 CI current CTRF report (1,061 passed) and this R2 CTRF report (1,070 passed). Result: `No previously passing tests regressed or disappeared.`
- R1 CI run `49175832743`, job `151277050081`, is baseline evidence only; it is not represented as an isolated R2 run. The local R2 test run was not process/network isolated.

## Security and preserved limitations

Provider request authorization, request-gate code, activation restrictions, and pricing configuration were untouched. The full suite includes the provider-gate tests; for example, `GATE_010_MissingAuthorizationProducesZeroSends` and `GATE_011_UnauthorizedDestinationIsRejected` assert zero sends (`tests/AgentEvaluationTests/Security/OpenAIRequestGateTests.cs:105-158`). No live provider request was intentionally made and no OpenAI inference expense was incurred. Network isolation and independent expenditure telemetry were not established for this local R2 run; R2-AC-016 and R2-AC-017 remain pending.

The approved pricing schedule was not changed. The 30-minute calculation is a deterministic contract test, not evidence that synthetic cache-write fields match official provider billing behavior. The accepted FIN-PRICING-002C limitation remains: missing/ambiguous streaming terminal billing evidence stays unknown; twelve-hour retention is unauthorized; the eight partial META requirements remain unresolved; in-memory accounting is not durable or invoice-reconciled. Independent technical acceptance and human approval remain pending.
