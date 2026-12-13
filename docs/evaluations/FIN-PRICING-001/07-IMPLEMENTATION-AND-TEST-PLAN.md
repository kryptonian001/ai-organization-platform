# FIN-PRICING-001 — Implementation and Test Plan

**Assessment date:** 2026-12-12

## Objective

Implement the first authorized financial pricing/reconciliation task after owner approval, without enabling inference, adding dependencies, migrating APIs, changing retry policy, or weakening the production activation interlock.

## Blockers

- Owner approval for 12h Chat Completions and cache-write native metadata is unresolved.
- Provider-effective pricing dates beyond current model/pricing publication evidence are unresolved.
- Provider cancellation/partial-output billing guarantees are unverified.
- Provider request/usage line-item APIs and invoice reconciliation are not implemented/authenticated and not authorized.
- The estimated input ceiling is not a mathematically verified provider ceiling.
- Provider actual Fast tier downgrade/ramp behavior may differ from requested tier.

## Ordered implementation steps

1. **Contract extension, no behavior change**
   - Add optional cache-write, reasoning, retention, request ID and reconciliation fields to `src/Organization.Contracts/Usage/TokenUsageRecord.cs`.
   - Add appended enum values `KnownZero`, `UnknownCost`, `PendingReconciliation`, `ProviderReported` to `src/Organization.Contracts/Financial/UsageCostStatus.cs` if required.
   - Preserve existing constructor/enum numeric compatibility.

2. **Pricing snapshot contract**
   - Extend `src/Organization.Contracts/Financial/ModelPricing.cs` with optional context band, cache-write, region, alias and provider-effective fields.
   - Keep existing positional fields and add optional named fields.
   - Do not remove `BillingProfile` or approved metadata fields.

3. **Catalog lookup and validation**
   - Update `src/Organization.Infrastructure/Financial/InMemoryModelPricingCatalog.cs`.
   - Resolve exact model/provider/tier/context/region/category/effective time; reject ambiguity, duplicates and missing profiles.
   - Preserve `IModelPricingCatalog.Find(...)` compatibility as a wrapper or overload.

4. **Configuration loader**
   - Extend `src/Agents.WebAPI/Configuration/ModelPricingConfiguration.cs` and a future owner-approved `appsettings.json` section.
   - Validate explicit UTC/offset effective dates, prices, category precision, context bounds and approvals.
   - Fail startup for missing or ambiguous current snapshots.

5. **Usage adapter**
   - Update `src/Agents.Runtime/Middleware/UsageTrackingChatClient.cs` and `StreamingUsageAccumulator.cs`.
   - Extract cache-read/reasoning when native/exposed; capture cache-write/reasoning/request ID via approved custom mechanisms only.
   - Preserve null/Unknown for missing metadata.

6. **Usage cost calculator**
   - Update `src/Organization.Application/Services/Financial/UsageCostCalculator.cs`.
   - Add context and mutually exclusive cache/write category validation.
   - Return Calculated only for complete, supported usage.
   - Return Estimated or Unknown/Pending for fallback/missing pricing.

7. **Request bound calculator**
   - Extend `src/Organization.Application/Services/Financial/RequestCostBoundCalculator.cs` or add a versioned policy snapshot.
   - Preserve existing `Bounded` only for complete verified coverage.
   - Keep engineering estimate in its existing Estimated status.

8. **Aggregation and endpoint/status projection**
   - Update `src/Organization.Application/Services/Financial/UsageCostAggregator.cs` and `UsageCostRecord`.
   - Separate numeric calculated, estimated, unknown/pending, and provider-reported totals.
   - Preserve duplicate request ID and currency validation.

9. **Composition and interlock verification**
   - Wire new adapters in `src/Agents.WebAPI/Program.cs` and existing composition extensions.
   - Preserve Standard-only model/tier gating, retry=0, max input/output policy and serialized request gate.

10. **Deterministic tests**
   - Add tests to the existing project only, if/when owner authorizes test changes. This assessment added no tests.
   - Run the full deterministic suite and preserve 748 baseline plus newly approved tests.

## Proposed exact contract changes

- `ModelPricing`: optional context band, cache write prices, regional multiplier, aliases, provider effective date.
- `TokenUsageRecord`: optional cache write 30m/12h, reasoning count, cache-retention category, actual region, request IDs, provider usage timestamp.
- `UsageCostStatus`: appended statuses for KnownZero, UnknownCost, PendingReconciliation, ProviderReported.
- `UsageCostRecord`: optional immutable pricing snapshot ID, provider expenditure, reconciled amount, reconciliation status and reason.
- `RequestCostBoundPolicy`: optional context bands, 12h/write/region modifiers and snapshot ID.
- `IModelPricingCatalog`: add a versioned snapshot lookup method/overload while preserving existing `Find`.

## Applicable patterns

- Clean Architecture/Ports and Adapters: provider adapters in AI/OpenAI/runtime, domain contracts in Organization.Application/Contracts.
- Fail closed: unknown model, tier, category, rate or coverage is not zero.
- Immutable pricing snapshot: effective dates and pricing ID stored with transaction.
- Checked decimal arithmetic: no float for monetary calculations.
- Explicit status model: separate estimate, calculation, reconciliation and provider-reported expenditure.
- Serialized authorization gate: no weakening or API migration.

## Dependencies

No dependency additions or upgrades are authorized for this task. The existing SDK may expose sufficient native usage fields only after custom mapping. If cache-write/request-ID support requires package changes, owner approval and a new implementation task are required.

## Deterministic test cases

| ID | Scenario | Expected result |
|---|---|---|
| FIN-PRICING-100 | Luna exact alias, Standard, exactly 272,000 input | Ordinary $0.10, cached $0.01, 30m $0.125, output $0.50; 12h excluded |
| FIN-PRICING-101 | Luna 272,000 input | Short-context band |
| FIN-PRICING-102 | Luna 272,001 input | Long-context band full-request multiplier |
| FIN-PRICING-103 | 10,000 input: 4,000 cached, 2,000 30m write | Ordinary 4,000; total $0.00119 example in 1,000 output case |
| FIN-PRICING-104 | Cached + write sum > input | InvalidUsage |
| FIN-PRICING-105 | Negative input/output/cache/reasoning | InvalidUsage |
| FIN-PRICING-106 | Missing cache-write metadata | Unknown/Pending or conservative estimate; never 0 |
| FIN-PRICING-107 | Reasoning=300, output=1000 | Output cost uses 1000 once, no separate reasoning add-on |
| FIN-PRICING-108 | Missing actual model | Unknown/Estimated according to approved policy; don't silently infer catalog |
| FIN-PRICING-109 | Actual tier differs from requested | Preserve both and resolve actual only if cataloged |
| FIN-PRICING-110 | Fast actual tier on request | Preserve unauthorized policy; no runtime activation unless future owner task |
| FIN-PRICING-111 | Actual input 272001 but estimate 16384 | Use actual usage context for calculated cost; estimate remains estimate |
| FIN-PRICING-112 | Regional global vs EU | Region=1.10 only for eligible endpoint |
| FIN-PRICING-113 | Invalid/expired/ambiguous pricing snapshot | MissingPricing/UnsupportedPricing/UnknownCost |
| FIN-PRICING-114 | Decimal overflow | ArithmeticOverflow or reject, never silently wrap |
| FIN-PRICING-115 | Provider invoice cost differs from calculated | Both values retained; variance/pending reconciliation |
| FIN-PRICING-116 | Cancelled before transmission proven | KnownZero provider cost only |
| FIN-PRICING-117 | Cancelled after transmission/no usage | PendingReconciliation/UnknownCost |
| FIN-PRICING-118 | Failed server 500/no usage | UnknownCost |
| FIN-PRICING-119 | Flex resource unavailable | KnownZero provider cost based on explicit provider evidence |
| FIN-PRICING-120 | Stream last usage only | Aggregate once |
| FIN-PRICING-121 | Multiple stream usage reports | Ambiguous unknown, not ordinary fallback |
| FIN-PRICING-122 | Duplicate request ID | Rejected |
| FIN-PRICING-123 | Mixed currency | Rejected |
| FIN-PRICING-124 | Unknown billing category | Fail closed |

## Regression preservation

- Run the full `dotnet test` command from the assignment.
- Preserve baseline 748 passing deterministic tests.
- No external provider request in test execution.
- Preserve the 16,384 input and 2,048 output limits and retry=0.
- Preserve production inference interlock until owner authorizes monetary reservations and activation separately.
- Do not run authenticated provider calls or enable provider inference.

## Acceptance criteria

- Exact Luna short/long/tier/cache/region values are owner-approved and checked in if requested.
- Cache categories and reasoning are mutually exclusive and no double count occurs.
- Unknown or missing data never becomes numeric zero.
- Actual model/tier and pricing snapshot are preserved.
- Pre-request estimates remain explicitly estimated and never verified bounds.
- Reservation and reconciliation remain separate until implementation is approved.
- Existing 748 tests remain passing and new deterministic tests pass.

## Level-of-effort estimates

| Estimate | Range | Basis |
|---|---|---|
| AI-assisted Copilot-led | 3-5 engineering days | 12 contract/configuration/calculator files and comprehensive test matrix |
| Human-led review/implementation | 5-8 engineering days | Independent pricing review, security/architecture review and test validation |
| Blocked owner decisions | Not included | Depends on unresolved billing metadata and approval scope |

## Required owner decisions

1. Approve official Luna short/long/tier/rate snapshot.
2. Approve 30m/12h cache-write implementation scope.
3. Approve regional premium activation.
4. Approve estimated versus verified bound policy and safety margin.
5. Approve unknown/pending status and reservation behavior.
6. Approve whether provider request-ID and custom pipeline metadata are required.
7. Approve test modifications and future source changes.
