# FIN-PRICING-002D-R2 - Financial Recorder Architectural Review

## Scope and conclusion

This is the read-only R1-SRC-003 investigation at reviewed starting commit `be0a9db3c388734b1a76b5802f495aff4f395c75`. No recorder/interface implementation or test was changed for this finding.

**Recommended disposition: Accept with documented limitation.** The current recorder is best interpreted as an in-memory evidence store, not a validated-only accounting store. Its interface does not promise validated records; insertion enforces identity and duplicate integrity but does not validate amounts. The only production write path validates calculator output before insertion, and the only production financial read path takes an atomic snapshot and passes it with authoritative usage and conflicts through the aggregator, which validates before any calculated amount reaches a subtotal. Invalid monetary claims can be retained as evidence and are excluded at consumption. Residual risk: direct/future callers can poison an identity and block later recovery; all future consumers and durable stores must treat raw recorder rows as untrusted until validated.

## Recorder contract and implementation

`IFinancialUsageRecorder` exposes `RecordFinancial`, two direct `GetFinancialRecords` methods, and `GetFinancialSnapshot` (`src/Organization.Application/Interfaces/Usage/IFinancialUsageRecorder.cs:12-20`). It has no XML contract promising that returned or stored records were validated. `IUsageRecorder` separately exposes usage write/read (`src/Organization.Application/Interfaces/Usages/IUsageRecorder.cs:5-13`).

```csharp
if (record.RequestId == Guid.Empty) throw ...;
lock (_financialSync)
{
    if (!_financialRecords.TryGetValue(record.RequestId, out var existing))
    {
        _financialRecords.Add(record.RequestId, record);
        return FinancialRecordDisposition.Added;
    }
    ...
}
```

`src/Organization.Infrastructure/Usage/InMemoryUsageRecorder.cs`, `RecordFinancial` 32-55: insertion checks null/non-empty request identity and serializes first-writer/duplicate/conflict handling. It does not call `FinancialUsageCostRecordValidator`.

The recorder returns arrays/snapshot copies under the same lock (`InMemoryUsageRecorder.cs:58-86`). It retains one record per RequestId plus a separate conflict-ID set; it has no delete/replace/recovery operation. Its retention evidence collection is immutable/defensively copied by the contract, but that is not monetary validation (`UsageCostRecord.cs:44-57`).

## Production call paths and complete consumer inventory

| Component | File and method | Read/write operation | Validation performed | Trust classification | Risk |
|---|---|---|---|---|---|
| Usage tracking middleware | `src/Agents.Runtime/Middleware/UsageTrackingChatClient.cs`, `RecordUsage` 405-479 | Writes usage, calculates and calls `RecordFinancial` | After recording usage, invokes `IActualUsageCostCalculator.Calculate`; calls `FinancialUsageCostRecordValidator.MatchesUsage` before writing; fails explicitly on mismatch/conflicting duplicate. `MatchesUsage` validates structural invariants and identity/evidence, not approved rates (see document 20). | Trusted production producer, but its result is not cryptographically/unforgeably authenticated. | Current production path protects against malformed shape/identity; price provenance is a separate R1-SRC-001 risk. A financial write failure leaves usage visible and exposure unresolved. |
| Development cost endpoint | `src/Agents.WebAPI/Extensions/DevelopmentEndpointExtension.cs`, `MapDevelopmentEndpoints` GET `/test/usage/{executionId}/cost`, 16-45 | Reads usage and one financial snapshot | Calls aggregator with selected usage, snapshot records and conflict IDs; usage-aware aggregator calls `MatchesUsage` and normalizes invalid records before totals (`UsageCostAggregator.cs:125-165, 282-297`). | Validated consumption surface; Development-only HTTP mapping (`Program.cs:239-242`). | No invalid monetary total from this route contributes to calculated subtotal; invalid/conflicting/missing results remain unresolved. |
| Development raw usage endpoints | `DevelopmentEndpointExtension.cs`, GET `/test/usage` and `/test/usage/{executionId}`, 48-64 | Reads usage only; no financial recorder call | No financial amount is read or returned. | Development diagnostics. | Does not bypass financial validation because it exposes usage records, not financial records or amounts. |
| Direct `GetFinancialRecords()` APIs | `IFinancialUsageRecorder` 16-20 / `InMemoryUsageRecorder` 58-74 | Production source search found no caller. | None by the getter itself. | Public API available to future in-process callers; no current production consumer. | A future caller could bypass the aggregator. |
| Direct `Aggregate(query, costs)` API | `IUsageCostAggregator` 8-19; `UsageCostAggregator.Aggregate` 68-75 | Production source search found no caller other than the usage-aware development endpoint using the overload with usage. | Cost-only overload applies structural `TryValidate`/normalization, but cannot establish usage coverage or pricing provenance. | Public application API, not current production route. | Future consumer must not interpret a structurally valid record as provenance-authenticated. |

`Program.cs:124-128` registers one singleton `InMemoryUsageRecorder` behind both recorder interfaces; `:184-193` registers calculator and aggregator. Source search found exactly one production `RecordFinancial` invocation (middleware), one production `GetFinancialSnapshot` invocation (development cost endpoint), and no production `GetFinancialRecords` calls. No current agent tool directly receives/calls the financial recorder. No externally reachable POST or other route accepts `UsageCostRecord` or monetary amounts. The development endpoint is mapped only when `builder.Environment.IsDevelopment()`.

## Trust boundary and consumption behavior

The producer call path is:

1. `UsageTrackingChatClient.RecordUsage` records the `TokenUsageRecord` first (`:405-433`). A usage-store failure after a successful/incomplete provider call is surfaced as `UsageRecordingException`.
2. If calculator and financial recorder exist, middleware calculates a result, runs `MatchesUsage`, then writes it (`:436-458`). A mismatch or conflicting duplicate is an explicit failure, not silently accepted.
3. The development read path fetches the usage population and an atomic `(records, conflicting request IDs)` snapshot (`DevelopmentEndpointExtension.cs:30-43`).
4. The usage-aware aggregator constructs unresolved rows for multiple usage entries, conflicts, missing records, or records failing `MatchesUsage`; only validated candidates reach currency totals (`UsageCostAggregator.cs:125-197`). `NormalizeRecord` changes malformed financial records to InvalidUsage and nulls all monetary categories/total (`:282-297`).

Unknown and invalid status records with null amounts are intentionally recordable; the recorder must preserve this evidence rather than reject all non-calculated statuses. `COST_079_Through_COST_083_FinancialRecorderUsesOneIdentityAndRetainsUnknownRecords` asserts Added/IdenticalDuplicate/ConflictingDuplicate, one retained Unknown row and null amount (`tests/AgentEvaluationTests/Financial/UsageCostAggregationTests.cs:21-35`). `COST_R1_InconsistentMonetaryCategoriesAreExcludedFromTotals` proves a structural monetary inconsistency is excluded at consumption (`:352-362`). R2's `InvalidRetentionEvidenceCannotContributeToCalculatedAggregateSubtotal` verifies negative retention cannot contribute to calculated totals (`:364-384`).

## Answers to R1-SRC-003 questions

### A. Recorder responsibility (1-7)

1. The interface defines record, direct read, and atomic snapshot operations; the implementation provides process-local storage and duplicate/conflict tracking (`IFinancialUsageRecorder.cs:12-20`, `InMemoryUsageRecorder.cs:8-15, 32-86`).
2. No validated-only promise exists in the interface.
3. Its documentation does not call it either an evidence store or a trusted accounting store. Its implementation supports the evidence-store interpretation; this report makes that trust contract explicit for current usage.
4. Before insertion it checks null and RequestId != Guid.Empty; it then checks structural equivalence only for a duplicate. It does not call the shared validator (`InMemoryUsageRecorder.cs:32-55`).
5. Getters return snapshots but do not validate (`:58-86`).
6. Yes. A malformed calculated record with a non-empty ID can be stored. Source establishes acceptance; no direct invalid-first insertion test exists.
7. Yes. First insertion occupies the identity. A non-equivalent later record yields ConflictingDuplicate and does not replace the first (`:42-55`).

### B. Consumer inventory (8-14)

8. The only production `RecordFinancial` caller is `UsageTrackingChatClient.RecordUsage` (`UsageTrackingChatClient.cs:452`).
9. The only production financial retrieval caller is `DevelopmentEndpointExtension` using `GetFinancialSnapshot` (`DevelopmentEndpointExtension.cs:38-43`).
10. No production source caller of `GetFinancialRecords()` or `GetFinancialRecords(executionId)` was found. Direct test callers include the recorder tests and endpoint tests.
11. Middleware validates with `MatchesUsage` before the write; endpoint aggregation validates on consumption. There is no current production direct-reader path that consumes monetary values from the getters.
12. No production endpoint/report/diagnostic was found consuming raw financial amounts directly. The cost endpoint returns an aggregate after validation; raw usage endpoints do not return financial records.
13. No current production caller bypasses usage-authoritative aggregation when presenting financial totals. The cost-only aggregate API remains available for future in-process use and is not a trusted-provenance boundary.
14. Actual tests prove malformed categories and negative retention are excluded; no assertion proves direct getters validate (they do not). Invalid insertion before valid recovery and fabricated-rate acceptance are not covered by dedicated tests.

### C. Accounting integrity (15-22)

15. An invalid record does not contribute to calculated subtotals when consumed by the aggregator: normalization clears amounts, and usage-aware matching creates unresolved rows. This is enforced by source and the cited aggregation tests.
16. Yes. Any non-empty-ID record participates in duplicate comparison; an invalid first record may cause a later valid record to be marked conflicting. This affects recovery, not an accepted monetary subtotal.
17. Yes. The valid later record is not stored. The conflict is retained and the usage-aware endpoint reports InvalidUsage/unresolved coverage rather than counting the first monetary claim.
18. Yes on the production endpoint: authoritative usage remains the population, and invalid/conflicting rows are unresolved, so complete exposure is false. If the financial write fails, middleware throws after usage was recorded and the endpoint can still show the missing result as Unknown.
19. Yes. Conflict RequestIds remain in `_financialConflicts` and are returned in the atomic snapshot (`InMemoryUsageRecorder.cs:53-55, 77-85`); the aggregator consumes them (`UsageCostAggregator.cs:135-140`).
20. There is no deletion/replacement/recovery API. An invalid first insertion can be surfaced but not repaired in this process-local recorder; a process restart discards all state. No durable repair path exists.
21. Blanket insertion rejection would be wrong: Unknown, MissingPricing, Unsupported, Unauthorized and Invalid evidence outcomes are meaningful, non-priced exposure records. Any future write validation must preserve these rows while ensuring malformed calculated monetary claims cannot become trusted accounting input.
22. Infrastructure already references Application and Contracts (`Organization.Infrastructure.csproj:9-12`), so it could technically call the shared validator without a new project edge. Whether that dependency is appropriate belongs at the application recording boundary; validation there must remain structural and must not pretend to check pricing provenance.

### D. Future architecture (23-27)

23. The interface can be implemented by future SQL Server persistence, but its present contract does not express trust status or transactional guarantees. A durable implementation must not imply that raw rows are validated-only.
24. A future budget service that reads direct records could consume false calculated amounts unless it uses a validated application boundary. No budget-enforcement service exists in this scope.
25. Consumption validation is mandatory and present. Insertion validation of monetary claims is also appropriate before a future trusted accounting store, but it must not discard unknown/invalid evidence. In this application, middleware validates before writing and aggregator revalidates before accounting.
26. Calling `TryValidate` at insertion would repeat structural checks but not repeat pricing calculation; duplicating rates/formula in the validator is not appropriate. A dedicated application recording service or validated-result input could own the trust boundary.
27. For current process-local scope, contract clarification and the enforced consumer path are sufficient with this documented limitation; recorder insertion is not an authorization boundary and must not be used as one. Before durable persistence, direct financial reads, budget enforcement or external financial reporting, establish validated-write and validated-read contracts and recovery semantics.

## Required scenario analysis

| Scenario | Current disposition | Evidence/test status |
|---|---|---|
| Valid financial record inserted | Accepted as Added. | Source; duplicate behavior covered by `COST_079_Through_COST_083...` and `DifferentAmountPricingSnapshotAndRetentionEvidenceAreConflictingDuplicates`. |
| Invalid monetary record inserted | Accepted if RequestId is non-empty; later aggregation converts it to invalid and clears amounts. | Source-established; no test specifically inserts invalid-first. |
| Unknown-cost record inserted | Accepted and preserved with null amount. | Tested by `COST_079_Through_COST_083...`, `UsageCostAggregationTests.cs:21-35`. |
| Invalid record retrieved directly | Getter returns it without validation. | Source-established (`InMemoryUsageRecorder.cs:58-74`); no test for direct-invalid retrieval. |
| Invalid record consumed by aggregator | Excluded from calculated subtotal; retained as invalid/unresolved. | Tested by category-inconsistency `:352-362` and R2 negative-retention `:364-384`. |
| Invalid record inserted before valid equivalent request | First record remains; non-equivalent valid result is a conflict and cannot replace it; endpoint marks unresolved. | Source-established (`InMemoryUsageRecorder.cs:40-55`; `UsageCostAggregator.cs:135-160`); no invalid-first recovery test. |
| Conflicting duplicate | First record preserved; RequestId conflict observed atomically and coverage becomes invalid/unresolved. | Tested by concurrent and coverage conflict cases (`UsageCostAggregationTests.cs:51-67, 400-416`). |
| Concurrent invalid and valid submissions | Lock serializes writes; whichever arrives first is retained, a non-equivalent second submission marks conflict. Endpoint sees the conflict independent of winner. | Source-established; concurrency tests cover conflicting records, not specifically invalid-versus-valid. |
| Financial recorder failure | Usage has already been recorded; completed/incomplete calls surface `UsageRecordingException`, leaving missing financial exposure rather than fabricated zero. | `COST_113_FinancialRecordingFailureIsExplicitAfterSuccessfulProviderCall`, `ActualFinancialApplicationTests.cs:183-211`; no durable retry/recovery. |

## Recommendation, residual risk, and missing tests

The recorder is not a trusted accounting store; it is an in-memory evidence store whose amounts require validation at every financial consumption boundary. Current production uses satisfy that rule: one middleware writer checks record/usage consistency and one development financial consumer aggregates against authoritative usage and validates before totals. Invalid evidence is preserved, conflicting identities are observable, and conflicts fail closed. Thus **Accept with documented limitation** is recommended for the current process-local scope, not as approval for direct reads or future persistence.

Remaining risk: an in-process caller can insert an invalid/non-equivalent first row and block repair for that request identity; the direct getters themselves do not establish trust. There is no external financial write route or current agent-tool caller. Do not describe the behavior as an exploitable remote vulnerability.

No existing deterministic test covers (a) invalid-first then valid-later accounting recovery, (b) direct retrieval of an invalid row, or (c) invalid-vs-valid concurrent submission order. Add these only if insertion semantics or durable persistence are separately authorized. Tests for any future implementation must preserve Unknown/Invalid evidence, ensure invalid money never reaches calculated subtotals, retain conflict IDs, leave exposure incomplete, and verify an explicit repair/reconciliation policy.

No code change addressing R1-SRC-003 was made. Independent architectural acceptance remains outside this report's authority.
