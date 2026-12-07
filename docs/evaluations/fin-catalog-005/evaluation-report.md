# FIN-CATALOG-005 — Independent Provider Composition Isolation Evaluation

**Evaluation date:** 2026-12-06  
**Final determination:** **PASS — FIN-CATALOG-005 can be closed.** All listed architecture and composition criteria passed; the clean solution build and full MTP test suite passed. No source, test, project, dependency, or application configuration files were changed during this evaluation. Evaluation evidence is retained in this directory.

## Scope and method

Reviewed the current worktree implementation and all seven projects in `src/AIOrganizationPlatform.slnx`; checked source registration, project/package references, the resolved direct/transitive package graph, and existing deterministic test transports. Ran a clean full-solution build before tests. Because that build succeeded, ran the complete `AgentEvaluationTests` suite with `dotnet test` under the repository's `global.json` (`test.runner: Microsoft.Testing.Platform`). Compared all current TRX `testName` values to the preserved FIN-CATALOG-004 TRX.

## Architecture findings

| Acceptance criterion | Result | Evidence |
|---|---|---|
| SDK client construction is in `AI.OpenAI` | Passed | `src/AI.OpenAI/OpenAIServiceCollectionExtensions.cs:51-59` constructs `OpenAI.Chat.ChatClient`; WebAPI has no SDK constructor. |
| Provider default options/transport configuration is in `AI.OpenAI` | Passed | `src/AI.OpenAI/OpenAIServiceCollectionExtensions.cs:38-40` registers provider settings and default `OpenAIClientOptions` via `TryAddSingleton`. This permits callers/tests to replace options before provider client resolution. |
| Provider DI extension is exposed | Passed | `src/AI.OpenAI/OpenAIServiceCollectionExtensions.cs:27-32`, `AddOpenAIProviderClients`. |
| WebAPI uses the extension and has no SDK construction | Passed | `src/Agents.WebAPI/Program.cs:35-65`. The host maps the provider client into its usage-tracking layer. |
| Unnecessary direct OpenAI package refs removed from WebAPI | Passed | `src/Agents.WebAPI/Agents.WebAPI.csproj:10-25` contains no direct OpenAI-specific package reference. The previous direct `Microsoft.Agents.AI.OpenAI` and `Microsoft.Agents.AI.Hosting.OpenAI` references are gone. |
| Application and runtime projects free of OpenAI packages | Passed | `resolved-dependencies.json`: neither `Organization.Application` nor `Agents.Runtime` has direct or transitive OpenAI, Microsoft.Extensions.AI.OpenAI, Microsoft.Agents.AI.OpenAI, Microsoft.Agents.AI.Hosting.OpenAI, or System.ClientModel package entries. |
| No circular project dependencies | Passed | The solution project graph is acyclic. `AI.OpenAI -> Organization.Contracts`; `Agents.Runtime -> Organization.Application, Organization.Contracts`; `Organization.Infrastructure -> Organization.Application, Organization.Contracts`; `Agents.WebAPI -> Agents.Runtime, AI.OpenAI, Organization.Application, Organization.Contracts, Organization.Infrastructure`. |
| No unauthorized package upgrades | Passed | Compared current resolved dependencies with `docs/evaluations/fin-catalog-004/resolved-dependencies.json`: zero package version increases. Two WebAPI transitive versions resolved downward after provider package removal: System.ClientModel 1.16.0 to 1.15.0, System.Memory.Data 10.0.10 to 10.0.9. |

### Direct versus transitive dependencies

`AI.OpenAI` directly references OpenAI 2.14.0, Microsoft.Extensions.AI.OpenAI 10.11.0, and Microsoft.Extensions.AI.Abstractions 11.0.1; System.ClientModel 1.15.0 is transitive. WebAPI has no direct OpenAI package reference, but its resolved graph legitimately still contains provider-related transitive packages: Microsoft.Agents.AI.Hosting.OpenAI 1.13.0-alpha.260703.1 comes through the direct Microsoft.Agents.AI.DevUI 1.13.0-preview.260703.1 dependency; OpenAI 2.14.0 and Microsoft.Extensions.AI.OpenAI 10.11.0 are also reachable through AI.OpenAI and DevUI. `dotnet nuget why` confirms these paths. The test project retains a direct Microsoft.Agents.AI.OpenAI 1.28.0 reference for test code; it is not an application project dependency. No direct/transitive OpenAI packages were found in Organization.Application or Agents.Runtime.

## Application composition

- `src/Agents.WebAPI/Program.cs:27-33` declares exactly the four employee keys: `CTO`, `SRE`, `SoftwareEngineer`, and `QAEngineer`.
- Lines 38-44 register the provider extension. Lines 46-65 register each keyed `IChatClient` as `UsageTrackingChatClient(OpenAIProcessingTierChatClient(...))`. There is no unkeyed default `IChatClient` registration in application composition.
- `src/AI.OpenAI/OpenAIProcessingTierChatClient.cs:90-119` rejects caller-supplied model changes and raw native options; lines 125-164 set the authorized provider options and preserve tier interpretation. Existing non-streaming and streaming paths remain wrapped.
- The extension's `TryAddSingleton<OpenAIClientOptions>` allows test transports to replace the SDK options. `SyntheticIntegrationTestHost` installs an in-process rejecting handler; processing-tier integration tests install synthetic response handlers; `CheckedInPricingWebApplicationFactory` uses a rejecting handler.
- `Program.cs:130-133` maps development endpoints only under the Development environment. This is environment gating, not a live-provider authorization mechanism.
- The existing integration tests verify one keyed registration per role, no unkeyed default client, requested/actual processing tiers, model/native-option rejection, and rejecting/synthetic transport behavior.

## Clean full-solution build

Commands and exits:

```text
dotnet clean src\AIOrganizationPlatform.slnx --verbosity minimal
exit code: 0

dotnet build src\AIOrganizationPlatform.slnx --no-incremental --verbosity minimal
exit code: 0
Build succeeded. 33 Warning(s), 0 Error(s).
```

The 33 distinct warning locations comprise 31 xUnit1051 cancellation-token analyzer warnings and 2 xUnit2031 Assert.Single-filter analyzer warnings in existing tests. The build log repeats those diagnostic lines in its captured output; the MSBuild summary and unique locations both report 33. **CS8321 count: 0**; the unused `FormatStory` local function is absent. No warnings were suppressed. Full output is in `build.log` (the clean command log is `clean-build.log`).

## Regression and discovery

The configured runner is Microsoft.Testing.Platform (`global.json`). Discovery inventory: 243 entries in `discovered-tests.txt`. Full suite execution used:

```text
dotnet test --project tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-build --no-restore --report-xunit-trx --report-xunit-trx-filename execution.trx --results-directory docs\evaluations\fin-catalog-005
```

**Exit code 0; 251 passed, 0 failed, 0 skipped.** The current TRX contains 251 named results. An exact `testName` comparison with the prior FIN-CATALOG-004 TRX found **249/249 prior named executions present, zero missing**, and exactly two additions:

1. `AgentEvaluationTests.Architecture.ProviderCompositionArchitectureTests.ProviderAndHostProjectDependenciesRespectTheAdapterBoundary`
2. `AgentEvaluationTests.Architecture.ProviderCompositionArchitectureTests.ProviderRegistrationUsesInjectedTransportAndEnforcesTier`

The 243 discovery entries reconcile to 251 executions because `DelegationValidationTests.ExecuteAsync_InvalidPlan_RejectsBeforeEmployees` is one discovered theory whose nine parameter rows produce nine named executions (net +8). The test suite contains 23 executions matching the processing-tier/composition test-name filters; synthetic/rejecting transport cases and both added tests passed. TRX, discovery JSON text, and command output are retained as `execution.trx`, `discovered-tests.txt`, and `execution.log`.

## Financial, security, and authorization status

No external provider request was made and external API expenditure was **$0.00** (the authorized limit is $0.00). Tests use synthetic responses or in-process rejecting transports; none of those requests reached an external provider. The suite uses WebApplicationFactory/TestServer and did not start an externally accessible listener. This evidence does **not** establish process-wide or OS-level network isolation; none was claimed or enforced.

Runtime model authorization remains outside FIN-CATALOG-005 and was not implemented or independently granted. `src/Agents.WebAPI/README.md:7-11,19-25` states live OpenAI execution is unauthorized at $0.00; checked-in configuration remains `gpt-6-luna` / `Standard` (`appsettings.json:54-55`). The configured processing tier is enforced in code, but this evaluation does not treat that as model authorization.

## Limitations and close decision

The WebAPI dependency graph still contains OpenAI-related transitive packages through its provider adapter and DevUI dependency; it has no direct OpenAI package references or direct SDK client construction. The suite's rejecting/synthetic transports are test-level safeguards, not global network controls. Existing xUnit analyzer warnings remain, but the build succeeds and the requested CS8321 warning is resolved. No acceptance criterion is blocked or failed. **FIN-CATALOG-005 can be closed.**
