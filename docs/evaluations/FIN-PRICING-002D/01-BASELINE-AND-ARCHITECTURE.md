# FIN-PRICING-002D - Baseline and Architecture

## Repository baseline

- Branch: `feature/FIN-PRICING-002D`; no new feature branch was created.
- Baseline/current source commit: `3906e8286cc4c3f4dc627c71adaa3c11b21f031f` (the requested main-derived base). Work is uncommitted.
- The baseline was checked out in a temporary detached worktree before source changes. The working tree was clean before implementation.
- Baseline test discovery: 958 test cases; execution: 966 passed, 0 failed, 0 skipped.
- Current test discovery: 1,025 test cases; execution: 1,033 passed, 0 failed, 0 skipped.
- Repository CTRF regression comparator: baseline 966 passed, current 1,033 passed; no previously passing test regressed or disappeared; 67 additional executions.
- Forced full-solution rebuilds: baseline 34 warnings / 0 errors; current 34 warnings / 0 errors. No new package references or project files were added.
- Local tests used synthetic transports, test hosts and mocks; no live provider call was made in the evaluated runs. Authorized API expenditure for these runs: $0.00.
- External network isolation was not established locally. The repository's Linux network-namespace CI workflow was not run; this Windows run is not described as network-isolated.

Commands/evidence: `dotnet test tests\AgentEvaluationTests\AgentEvaluationTests.csproj --seed 12345 --report-xunit-ctrf ...`; `.github/scripts/compare_test_results.py`; `dotnet build src\AIOrganizationPlatform.slnx --no-restore -t:Rebuild`. The baseline and current CTRF reports and discovery JSON were retained under the local temporary directory, not committed.

## Installed tool versions

- `global.json` requests .NET SDK 11.0.100 with `latestPatch`; the installed SDK used was 11.0.101.
- Test target: `net10.0`; runner: Microsoft.Testing.Platform.
- Verified package versions in `tests/AgentEvaluationTests/AgentEvaluationTests.csproj`: xunit.v3 4.0.4, Moq 4.21.0, Microsoft.Agents.AI and Workflows 1.28.0, Microsoft.Extensions.AI.Abstractions 11.0.1, OpenAI 2.14.0 in the provider project.
- Python 3.12 was installed locally only to execute the repository's existing comparator; it is not a repository dependency.

## Reused components and exact signatures

- `Organization.Contracts.Usage.TokenUsageRecord`: immutable request-level provider-independent usage record, with nullable counts, requested/reported identities, correlation IDs and billing evidence.
- `Organization.Application.Interfaces.Usage.IUsageRecorder`: `void Record(TokenUsageRecord)`, `IReadOnlyList<TokenUsageRecord> GetRecords()`, and `IReadOnlyList<TokenUsageRecord> GetRecords(Guid executionId)`.
- `Organization.Infrastructure.Usage.InMemoryUsageRecorder`: process-local usage store; now also implements financial recording.
- `Organization.Application.Interfaces.Financial.IModelPricingCatalog`: legacy `Find(provider, model, processingTier, effectiveAt)`, context-aware `Resolve(ModelPricingQuery?)`, and `FindSnapshot(Guid)`. Actual cost uses `Resolve`, not `Find`.
- `Organization.Contracts.Financial.ModelPricingSnapshot`, `ModelPricingQuery`, and `ModelPricingResolution`: existing immutable snapshot and context-resolution contracts.
- `Organization.Application.Interfaces.Financial.IRequestCostBoundCalculator.Calculate(RequestCostBoundInput, RequestCostBoundPolicy?)`: existing request-bound service retained unchanged.
- `Organization.Application.Interfaces.Financial.IUsageCostCalculator.Calculate(TokenUsageRecord)`: legacy context-free estimator retained for compatibility; it is not used for actual cost.
- New `IActualUsageCostCalculator.Calculate(TokenUsageRecord usage, DateTimeOffset calculatedAt)` and `IFinancialUsageRecorder.RecordFinancial(UsageCostRecord)` provide the evidence-aware actual path.
- `IUsageCostAggregator` retains the execution-summary overload and adds `Aggregate(UsageCostAggregationQuery, IEnumerable<UsageCostRecord>)` for multidimensional aggregation.

## Architecture assessment

Financial calculation lives in Organization.Application and uses provider-independent Organization.Contracts plus the existing catalog port. Organization.Infrastructure supplies the process-local adapter. Agents.Runtime calculates and records synchronously on the existing tracked client path. Agents.WebAPI composes the services and the development endpoint uses only the evidence-aware actual-cost service. No provider SDK reference was added to Contracts, Domain or Application.
