# Independent review handoff — FIN-BUDGET-001A

## Assignment and authority

Repository: `kryptonian001/ai-organization-platform`. Subtask #119, parent #20, initiative FIN-BUDGET-001. This is a repository-grounded design package only. No production implementation, tests, configuration or dependencies are changed. Do not treat this brief as authorization to create a branch, implement B–F, close an issue, execute provider requests or enable production inference.

## Verified repository baseline

- Branch `main`; commit `a5e44fdbebe5ce6e0e4042941512002079c91332`; pre-task worktree clean.
- Proposed `feature/FIN-BUDGET-001` branch was absent in local and GitHub branch listings; no branch created/switched.
- Accepted implementation `37b753488a31a05f2fd48eb8f118910ed65e5383` and final acceptance docs `ef6f174ce8dc5d06c5c4e6f18717e38f00918e7e` are ancestors of HEAD.
- SDK requested by `global.json`: 11.0.100 with latestPatch; installed SDK 11.0.101. Projects target net10.0. Existing package versions include OpenAI 2.14.0, Microsoft.Extensions.AI.OpenAI 10.11.0, Microsoft.Extensions.AI.Abstractions 11.0.1, Agents.AI 1.28.0 and xunit.v3 4.0.4.
- `dotnet test tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-restore --verbosity minimal`: **1,146 passed, 0 failed, 0 skipped**. Full rebuild: **0 errors, 34 warnings** (existing xUnit analyzer warnings); incremental build 0 warnings, 0 errors.
- No live provider requests were run; external provider expenditure is **$0.00**.
- Main has no discovered `.sln`; Visual Studio lists seven projects (Contracts, Application, Infrastructure, Runtime, AI.OpenAI, WebAPI, tests).
- Test project excludes `Budget/**`; account for this when selecting future test files.

## Predecessor acceptance inspected

1. `docs/evaluations/FIN-PRICING-002D/28-FINAL-INDEPENDENT-ARCHITECTURAL-ACCEPTANCE.md`: accepted with documented limitations; organization attribution and currency filtering deferments; no production inference authority.
2. `docs/evaluations/FIN-PRICING-002E/FIA/09-FINAL-INDEPENDENT-FINANCIAL-INTEGRITY-ACCEPTANCE.md`: accepted with limitations; 1,146 passes, 34 warnings; FIA-CLOSE-001 prohibits using aggregate EstimatedSubtotal for financial authority; no reservations/durability/invoice reconciliation.
3. `docs/evaluations/FIN-BOUND-002E-B/HANDOFF-FINANCIAL-RESERVATIONS.md`: reserve at existing accepted assessment point, preserve estimated-vs-verified semantics, keep unknown usage unknown, do not enable AllowEstimates absent mandatory reservations.
4. FIN-BOUND-001 evidence: `docs/evaluations/fin-bound-002a/identified-deficiencies.md` and `recommended-implementation.md`; explicitly states no FIN-BUDGET-001 artifact then existed and bound calculation is not spend authorization.
5. FIN-BOUND-002 policy/gate evidence: `docs/evaluations/fin-bound-002d/POLICY-ENFORCEMENT.md`, `CHATGPT-BRIEF.md`; input/billing evidence: `docs/evaluations/fin-bound-002a/input-token-bound-assessment.md`, `billing-coverage-assessment.md`.
6. Billing metadata limitations: `docs/evaluations/FIN-PRICING-002C/08-METADATA-LIMITATIONS.md`.

## Source files inspected

- Financial authority: `src/Organization.Application/Interfaces/Financial/IRequestCostBoundCalculator.cs`, `IActualUsageCostCalculator.cs`, `IEstimatedUsageCostCalculator.cs`, `IModelPricingCatalog.cs`; `src/Organization.Application/Services/Financial/RequestCostBoundCalculator.cs`, `ActualUsageCostCalculator.cs`, `FinancialUsageCostRecordValidator.cs`, `UsageCostAggregator.cs`; `src/Organization.Contracts/Financial/RequestCostBoundInput.cs`, `RequestCostBoundPolicy.cs`, `RequestCostBoundResult.cs`, `UsageCostRecord.cs`; `src/Organization.Contracts/Usage/TokenUsageRecord.cs`.
- Gate/security: `src/AI.OpenAI/Transport/OpenAIRequestGateHandler.cs`, `OpenAIRequestValidator.cs`, `OpenAITransportFactory.cs`, `src/AI.OpenAI/OpenAIServiceCollectionExtensions.cs`, `src/AI.OpenAI/Financial/OpenAIInputTokenBoundCalculator.cs`; `src/Organization.Application/Services/Security/InputTokenBoundPolicyEvaluator.cs`, `ProviderRequestPolicyEvaluator.cs`; `src/Organization.Contracts/Security/ProviderRequestAuthorization.cs`, `ProviderRequestPolicy.cs`; `src/Agents.Runtime/Context/ProviderRequestAuthorizationContext.cs`.
- Runtime/composition: `src/Agents.Runtime/Middleware/UsageTrackingChatClient.cs`, `Context/UsageExecutionContext.cs`; `src/Organization.Application/Interfaces/Usage/IFinancialUsageRecorder.cs`, `IUsageRecorder.cs`; `src/Organization.Infrastructure/Usage/InMemoryUsageRecorder.cs`; `src/Agents.WebAPI/Program.cs`, `Configuration/OpenAIRuntimeSettings.cs`, `InputTokenEstimationPolicyConfiguration.cs`; relevant project files and `tests/AgentEvaluationTests/AgentEvaluationTests.csproj`.

## Confirmed findings (repository facts)

All BUD-SRC-001–010 are confirmed. The current final provider gate is the right boundary and already validates the serialized request, policy, input assessment and single-use authorization before terminal transport. Real input calculation currently returns `Estimated`, null verified maximum and separate estimate; production config rejects AllowEstimates. `RequestCostBoundCalculator` exists and correctly rejects unverified input and incomplete coverage, but no trusted runtime policy resolution/invocation exists. Organization attribution is omitted in Program; employee is set to agent key in usage tracker, not persistent trusted identity. `InMemoryUsageRecorder` is not a budget store or atomic organization+employee ledger. Usage execution statuses, missing header/ID, transport exceptions and stream status cannot establish non-dispatch. Financial records are publicly constructible and recorder doesn't validate monetary authority; aggregator recalculates actual for display, not budget permission. Authorization consume is keyed by RequestId only and is not tied to reservation owner. Tool loops can result in multiple separate provider calls. No durable or cross-instance coordination exists.

## Proposed architecture and critical decisions

See package docs 04–09. One process-local, singleton `InMemoryBudgetReservationStore`, with one private lock and one state authority, tracks limits, settlement, reservations, suspension and audit. Application service resolves trusted mapping and approved policy, constructs `RequestCostBoundInput` from gate-verified input and host-enforced output/attempt constraints, calls existing calculator, and atomically reserves both organization and employee. Reservation handle contains reservation ID, request ID and opaque owner token; bind it once to the auth context and consume the auth against the exact handle. Mark Dispatched immediately before terminal send; after marker, no release. Every underlying provider call—including tool loops—has a unique request/reservation.

Only trusted settlement service retrieves original recorded usage by request ID and calls existing `IActualUsageCostCalculator`. Accept only fully qualifying Calculated or KnownZero. Unknown, Estimated, failure, cancellation, incomplete stream, disposal or financial operational error keeps full hold unresolved. Identical replay no-ops; conflicting evidence never reduces protection. Over-bound actual records full amount without clamp, preserves original bound, suspends organization and employee and needs explicit owner resolution.

Financial invariants: `Available = Limit - SettledAmount - OutstandingReservedAmount`; Outstanding includes Reserved, Dispatched and Unresolved. Both accounts mutate atomically; checked decimals and immutable snapshots; audit commits with state. USD/UTC calendar month `[start, next start)`, settle to original reservation period. Historical invoice attribution is not established.

## Contract inventory

Proposed types in `Organization.Contracts/Financial`: `BudgetPolicy`, `EmployeeBudgetAllocation`, `BudgetPeriod`, `BudgetReservation`, `BudgetReservationStatus`, `BudgetReservationHandle`, `BudgetReservationRequest`, `BudgetReservationResult`, `BudgetSettlementResult`, `BudgetAccountSnapshot`, audit event, trusted request-bound policy provenance. Proposed Application ports: `IBudgetReservationStore`, `IBudgetReservationService`, `IRequestCostBoundPolicyResolver`; singleton `BudgetReservationService`; Infrastructure singleton `InMemoryBudgetReservationStore`; strict WebAPI budget/bound policy configuration loaders. No new dependency and no duplicate cost engine. Full proposed C# API specifications are in `05-BUDGET-CONTRACT-SPECIFICATION.md`; not compiled or implemented.

## Remaining decisions and limitations

- BUD-A-042: owner must choose prior-period unresolved exposure policy. Alternatives in doc 04; recommended carry forward unresolved holds only, deduplicated and never erased by rollover.
- Actual organization/employee budget limits and configuration approver are unapproved; do not use illustrative `$10`.
- Owner must approve incident resolution and suspension-clearing authority/scope.
- Complete provider billing coverage/approval evidence is missing. `BillingCoverageVerified` cannot be inferred from pricing catalog availability.
- Real request-specific verified token upper bound is missing; public provider/SDK metadata limitations remain.
- Process-local state is lost on restart and not coordinated across instances. No durable recovery or invoice reconciliation.
- Production inference remains prohibited even if all A–F succeed; separate explicit approval required.

## Acceptance summary

BUD-A-001–058: **57 PASS, 1 PARTIAL (A-042), 0 FAILED, 0 BLOCKED, 0 DEFERRED**, design-only. See `12-BUD-A-001-058-TRACEABILITY.md`. This is not implementation or runtime acceptance.

## Exact artifact paths

- `docs/evaluations/FIN-BUDGET-001/A/01-REPOSITORY-BASELINE.md`
- `docs/evaluations/FIN-BUDGET-001/A/02-INDEPENDENT-ARCHITECTURE-ASSESSMENT.md`
- `docs/evaluations/FIN-BUDGET-001/A/03-APPROVED-ARCHITECTURE-DECISIONS.md`
- `docs/evaluations/FIN-BUDGET-001/A/04-FINANCIAL-MODEL-AND-INVARIANTS.md`
- `docs/evaluations/FIN-BUDGET-001/A/05-BUDGET-CONTRACT-SPECIFICATION.md`
- `docs/evaluations/FIN-BUDGET-001/A/06-RESERVATION-LIFECYCLE-AND-DISPATCH.md`
- `docs/evaluations/FIN-BUDGET-001/A/07-TRUSTED-POLICY-AND-IDENTITY.md`
- `docs/evaluations/FIN-BUDGET-001/A/08-SETTLEMENT-AND-FINANCIAL-INCIDENTS.md`
- `docs/evaluations/FIN-BUDGET-001/A/09-COMPOSITION-AND-INTEGRATION-DESIGN.md`
- `docs/evaluations/FIN-BUDGET-001/A/10-DETERMINISTIC-EVALUATION-STRATEGY.md`
- `docs/evaluations/FIN-BUDGET-001/A/11-IMPLEMENTATION-ROADMAP.md`
- `docs/evaluations/FIN-BUDGET-001/A/12-BUD-A-001-058-TRACEABILITY.md`
- `docs/evaluations/FIN-BUDGET-001/A/13-FINAL-DESIGN-ASSESSMENT.md`
- `docs/evaluations/FIN-BUDGET-001/A/CHATGPT-BRIEF.md`

## Changes and execution restrictions

Changes performed: these 14 requested Markdown design artifacts only. No production source, existing test, application configuration, package manifest/version, dependency, historical acceptance document or GitHub issue state modified. No live provider calls, inference activation, deployment, commit, push or branch creation. Provider expenditure: **$0.00**. No implementation was delegated.

## Recommendation

**No-Go for #120 until independent architectural review accepts this package and the owner resolves BUD-A-042 plus budget/policy and incident approvals required for the selected scope.** Even then, B/C/D remain synthetic-only and real provider execution remains blocked; #20 and #119 remain open.