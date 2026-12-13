# FIN-BOUND-002C Independent Evaluation Report

**Evaluation date:** 2026-12-10  
**Determination:** **Partial**  
**Scope:** Current worktree implementation; read-only evaluation. No production, test, dependency, or configuration files were changed by this evaluation. No GitHub issue was closed.

## Executive finding

The production composition implements a single gated `HttpClientPipelineTransport` path for the four keyed OpenAI clients. The authorization contract and interface are provider-independent; `AI.OpenAI` references `Organization.Application` and `Organization.Contracts`, not `Agents.Runtime`. The configured handler disables automatic redirects, and the request gate checks the destination, method, selected headers, body size, and serialized request before forwarding a byte-for-byte copy. The app registers all four employee clients through usage tracking and the secure provider adapter. Deterministic MAF tests cover all four keyed roles, real agent execution, structured output, a function loop, a four-step workflow, retry suppression, and direct provider decorator rejection.

The solution restores and builds successfully, and all 391 current deterministic test executions passed with zero skipped. Dependency versions match the supplied baseline. The regression comparison found 353 retained named executions, 37 new executions, and one test identity rename; no baseline execution is missing after accounting for the rename. Comparison details and raw output are preserved in this directory.

The determination remains **Partial**, not Passed, because multiple requested boundaries are supported by inspection rather than deterministic evidence, there is no persisted true-baseline test-run artifact, and two direct-access rejection tests use `Assert.ThrowsAnyAsync<Exception>`, which allows unrelated exceptions to satisfy the assertion. No confirmed bypass of the configured production path was demonstrated in this evaluation.

## Results

| Area | Finding | Evidence status |
|---|---|---|
| Authorization contract layering | Contract/interface are in `Organization.Contracts` / `Organization.Application`; `AI.OpenAI` has no `Agents.Runtime` project reference. Project graph is acyclic. | Verified by project files and full build. |
| Four keyed clients | `Program.cs` registers CTO, SRE, SoftwareEngineer, QAEngineer through `OpenAIProcessingTierChatClient` and `UsageTrackingChatClient`. | Inspected; role-theory integration tests passed. |
| Gate and transport | Mandatory gate wraps the terminal handler; configured SDK options with a transport replacement are rejected; the created client options set the canonical endpoint and zero retry policy. | Inspected; synthetic MAF traffic passed. Options replacement itself lacks a focused test. |
| Request validation | Method, HTTPS host/port/path, query/fragment/userinfo, host override, content type/encoding, max bytes, model/tier/reasoning/output limit/streaming, duplicates and unknown root properties are enforced by source. | Mixed: request tests cover URI/method and several payloads; several header/body cases are inspection-only. |
| Authorization lifecycle | Uses `AsyncLocal` state, a one-way atomic compare/exchange, expiration check and revocation on scope disposal. | Core consumed/expired/disposed/concurrency/independent-scope cases tested. Nested/out-of-order and ID reuse are inspection-only. |
| Streaming | The wrapper establishes authorization around the first enumerator advancement only, clears it before awaiting, and disposes scope before yielding updates. | Source-inspected; ordinary streaming, error and cancellation tests exist, but no assertion observes authorization at each yielded boundary or verifies the first-send timing contract directly. |
| Usage/correlation | Authorization and usage use the same local `requestId`; execution and assignment IDs are copied from the same execution context. Failure paths retain null token counts and rethrow. | Source-inspected. Existing provider-error tests verify failed status/null usage; explicit gate-rejection ID/correlation assertions are absent. |
| Application test hosts | Host factories use injected synthetic response handlers or the shared rejecting `ExternalProviderRequestGuard`; remaining direct transport replacements are standalone SDK tests. | Search and source inspection. No live provider access used. |
| Financial limits | No verified input-token bound, complete billing coverage, atomic monetary reservation, persistent financial enforcement, process-wide isolation, or agent function-tool authorization is established. | Explicitly out of scope / not claimed. |

## Build and regression results

- `dotnet restore src\AIOrganizationPlatform.slnx`: succeeded; all projects were up to date.
- `dotnet build src\AIOrganizationPlatform.slnx --no-restore`: succeeded, 0 warnings and 0 errors.
- Deterministic test suite: **391 passed, 0 failed, 0 skipped**. Detailed named execution output: [test-run.log](test-run.log).
- A first `dotnet test` attempt with VSTest `--logger` arguments was rejected by the repository's Microsoft.Testing.Platform runner and ran **zero** tests. It was not counted as a test failure; the supported detailed MTP invocation ran and passed all 391 tests. CLI help is preserved in [test-cli-help.log](test-cli-help.log).
- Baseline is 354 named executions per the supplied verified closure. Reconciliation: **353 unchanged identities; 37 new executions; one renamed identity** (`ProviderRegistrationUsesInjectedTransportAndEnforcesTier` → `ProviderRegistrationUsesInjectedTerminalHandlerAndEnforcesTier`); current total 391. No skipped/current failed executions. See [named-regression-reconciliation.txt](named-regression-reconciliation.txt).
- The exact 2B named-run log was not present in the repository. Named reconciliation used the preserved pre-security 354-execution output plus the committed `HEAD` test identity (only tracked existing test name change); this provenance is recorded in the reconciliation file. It is not represented as a newly rerun historical baseline.

## Dependencies and architecture

Restored production and test graphs resolve `System.ClientModel` 1.15.0, `OpenAI` 2.14.0, `Microsoft.Extensions.AI.OpenAI` 10.11.0 and `Microsoft.Extensions.AI.Abstractions` 11.0.1. `dotnet nuget why` confirms the same System.ClientModel version in the production and test graphs. No new NuGet dependency is introduced by the current implementation; `Organization.Application` does not directly reference OpenAI or System.ClientModel. Full package output is preserved in `production-packages.log`, `test-packages.log`, and `dependency-paths.log`.

`AI.OpenAI.csproj` references only `Organization.Application` and `Organization.Contracts`. `Agents.Runtime` references `Organization.Application` and `Organization.Contracts`. The Web API composes both. The graph has no reverse edge from the provider adapter to runtime, and no circular project dependency was observed.

## External requests and expenditure

All provider traffic exercised by tests used synthetic response handlers or the deterministic rejecting guard. Standalone SDK compatibility/retry tests also provide their own synthetic HTTP handlers. No live provider request was made or observed; authorized API expenditure was **$0.00**. Some tests intentionally invoke the synthetic terminal handler to verify success/failure behavior; those are not external provider requests. The evaluation does not claim process-wide network isolation.

## Open deficiencies

See [identified-deficiencies.md](identified-deficiencies.md) for missing deterministic scenarios, weak assertions, limitations and recommended evidence. See [transport-security-assessment.md](transport-security-assessment.md) for the detailed security boundary and bypass analysis.
