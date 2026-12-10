# FIN-CATALOG-005 — Independent Evaluation Brief

**Evaluated:** 2026-12-06  
**Determination:** **PASS — FIN-CATALOG-005 can be closed.**  
**Evaluation changes:** Documentation/evidence only; no application, test, project, dependency, or configuration files changed.

## Decision and criterion status

| Criterion | Status | Evidence summary |
|---|---|---|
| OpenAI SDK client construction isolated in AI.OpenAI | Passed | `src/AI.OpenAI/OpenAIServiceCollectionExtensions.cs:51-59` constructs the SDK client. |
| Default provider options/transport composition in AI.OpenAI | Passed | `src/AI.OpenAI/OpenAIServiceCollectionExtensions.cs:38-40` installs default `OpenAIClientOptions` through `TryAddSingleton`, leaving test override possible. |
| Provider DI extension exposed | Passed | `src/AI.OpenAI/OpenAIServiceCollectionExtensions.cs:27-32` exposes `AddOpenAIProviderClients`. |
| WebAPI uses adapter without constructing SDK client | Passed | `src/Agents.WebAPI/Program.cs:35-65`; no OpenAI SDK types/construction in WebAPI source. |
| Unnecessary direct OpenAI WebAPI package references removed | Passed | `src/Agents.WebAPI/Agents.WebAPI.csproj:10-25` has no OpenAI-specific direct PackageReference. |
| Organization.Application and Agents.Runtime have no concrete OpenAI direct/transitive dependency | Passed | Full resolved graph has none of OpenAI, Microsoft.Extensions.AI.OpenAI, Microsoft.Agents.AI.OpenAI, Microsoft.Agents.AI.Hosting.OpenAI, or System.ClientModel for either project. |
| No circular project dependencies | Passed | Verified solution project graph is acyclic. |
| No unauthorized package upgrades | Passed | Zero resolved package version increases versus the prior FIN-CATALOG-004 resolved inventory. Two WebAPI transitive versions moved down, not up. |
| Four keyed employee clients preserved | Passed | `src/Agents.WebAPI/Program.cs:27-33,46-65`: CTO, SRE, SoftwareEngineer, QAEngineer. |
| Usage tracking preserved in the provider chain | Passed | `src/Agents.WebAPI/Program.cs:52-64` wraps the keyed provider-tier client in `UsageTrackingChatClient`. |
| Processing-tier enforcement and caller override protections preserved | Passed | `src/AI.OpenAI/OpenAIProcessingTierChatClient.cs:90-119,125-164`; existing processing-tier tests pass. |
| No untracked application registration/bypass | Passed | Application registers keyed chains only; the no-unkeyed-client and one-per-role tests pass. |
| Synthetic transport injection preserved | Passed | Provider registration uses replaceable `OpenAIClientOptions`; synthetic/rejecting handler tests pass. |
| Development endpoints remain Development-gated | Passed | `src/Agents.WebAPI/Program.cs:130-133`. This is environment gating, not live model authorization. |
| Clean full-solution build | Passed | Exit 0; zero errors; 33 analyzer warning locations; CS8321 absent. |
| Regression and two new architecture tests | Passed | Exit 0; 251 pass, 0 fail, 0 skipped; all 249 previous named executions remain. |
| Financial/security evidence | Passed | $0.00 authorized and incurred; no provider request reached an external service. No process-wide network isolation claim. |

## Source and dependency details

The provider extension lives in `src/AI.OpenAI/OpenAIServiceCollectionExtensions.cs`. It uses `TryAddSingleton<OpenAIClientOptions>` (line 39) so application defaults belong to the adapter but a test/application can supply a replacement. SDK construction occurs in lines 51-55; a keyed `OpenAIProcessingTierChatClient` is registered for each supplied key in lines 41-60. The companion tier middleware is `src/AI.OpenAI/OpenAIProcessingTierChatClient.cs`: mismatched caller `ModelId` and caller `RawRepresentationFactory` are rejected at lines 96-117; native standard tier and reasoning configuration is applied at lines 125-138; provider-reported tier values are interpreted at lines 141-164.

`src/Agents.WebAPI/Program.cs:27-33` defines the four employee keys. Lines 35-44 call the DI extension with host-owned `OpenAIRuntimeSettings`; lines 46-65 register the `UsageTrackingChatClient` keyed execution chain; lines 130-133 restrict development routes to Development. `OpenAIRuntimeSettings` retains Standard-only processing-tier validation; it does not constitute model authorization.

Resolved package versions:

| Project | Direct provider-related packages | Provider-related transitive packages |
|---|---|---|
| `AI.OpenAI` | OpenAI 2.14.0; Microsoft.Extensions.AI.OpenAI 10.11.0; Microsoft.Extensions.AI.Abstractions 11.0.1 | System.ClientModel 1.15.0 |
| `Agents.WebAPI` | None | Microsoft.Agents.AI.Hosting.OpenAI 1.13.0-alpha.260703.1 (via Microsoft.Agents.AI.DevUI); Microsoft.Extensions.AI.OpenAI 10.11.0; OpenAI 2.14.0; System.ClientModel 1.15.0 |
| `Organization.Application` | None | None |
| `Agents.Runtime` | None | None |
| `AgentEvaluationTests` | Microsoft.Agents.AI.OpenAI 1.28.0 (test-only direct reference) | Provider packages via project/test dependencies |

Direct WebAPI references to Microsoft.Agents.AI.OpenAI and Microsoft.Agents.AI.Hosting.OpenAI are removed. A transitive hosting package remains via the direct Microsoft.Agents.AI.DevUI 1.13.0-preview.260703.1 dependency; OpenAI libraries also arrive via AI.OpenAI and DevUI. This is transitive package reachability, not direct SDK construction in WebAPI. No OpenAI-related package is resolved for Organization.Application or Agents.Runtime.

Compared to `docs/evaluations/fin-catalog-004/resolved-dependencies.json`, zero package versions increase. Two WebAPI transitive versions resolve downward: System.ClientModel 1.16.0 → 1.15.0 and System.Memory.Data 10.0.10 → 10.0.9. The WebAPI graph no longer contains Microsoft.Agents.AI.OpenAI 1.28.0.

## Build and regression results

Clean/build commands:

```text
dotnet clean src\AIOrganizationPlatform.slnx --verbosity minimal
exit 0

dotnet build src\AIOrganizationPlatform.slnx --no-incremental --verbosity minimal
exit 0; Build succeeded; 33 Warning(s); 0 Error(s)
```

Warning locations: 31 xUnit1051 (use `TestContext.Current.CancellationToken`) and 2 xUnit2031 (use the filtered `Assert.Single` overload). The log captured duplicate diagnostic lines, but both MSBuild's summary and distinct warning locations yield 33. No warnings were suppressed. CS8321 count is zero; the unused `FormatStory` local function is removed.

Runner: Microsoft.Testing.Platform per `global.json`. Discovery: 243 entries. Execution command:

```text
dotnet test --project tests\AgentEvaluationTests\AgentEvaluationTests.csproj --no-build --no-restore --report-xunit-trx --report-xunit-trx-filename execution.trx --results-directory docs\evaluations\fin-catalog-005
```

Exit 0. Results: 251 passed, 0 failed, 0 skipped. An exact case-name comparison against the preserved FIN-CATALOG-004 `execution.trx` found 249 baseline names and zero missing. The two additions are:

- `AgentEvaluationTests.Architecture.ProviderCompositionArchitectureTests.ProviderAndHostProjectDependenciesRespectTheAdapterBoundary`
- `AgentEvaluationTests.Architecture.ProviderCompositionArchitectureTests.ProviderRegistrationUsesInjectedTransportAndEnforcesTier`

Count reconciliation: the 243 discovery entries include the single discovered test theory `DelegationValidationTests.ExecuteAsync_InvalidPlan_RejectsBeforeEmployees`; its nine parameter rows produce nine execution names, adding eight over the discovery count. Thus 243 discovered entries reconcile to 251 executions. The synthetic transport, rejecting handler, keyed registration, model/native override, streaming, and processing-tier coverage passed.

## Financial, security, and out-of-scope status

Authorized external API expenditure is **$0.00** and observed expenditure is **$0.00**. No external provider request occurred. Integration fixtures install `ExternalProviderRequestGuard`, `RejectingProviderHandler`, or synthetic OpenAI response handlers; WebApplicationFactory uses in-memory TestServer. No externally accessible listener was started. This does not enforce or prove process-wide/OS-level network isolation.

Runtime model authorization is outside FIN-CATALOG-005 and remains unimplemented/ungranted. `src/Agents.WebAPI/README.md:7-11,19-25` explicitly says live provider calls are unauthorized and calls out the $0.00 limit. Current checked-in target remains `gpt-6-luna` / `Standard` in `src/Agents.WebAPI/appsettings.json:54-55`. Tier enforcement and pricing validation do not grant runtime model authorization.

## Unresolved deficiencies and artifacts

No acceptance-blocking deficiency was identified. Non-blocking caveats are the existing 33 xUnit analyzer warnings, transitive WebAPI provider package paths through DevUI/AI.OpenAI, and the absence of process-wide network isolation. Full resolved dependency inventory: `resolved-dependencies.json`; named discovery inventory: `discovered-tests.txt`; named execution evidence: `execution.trx`; build and test logs: `build.log`, `clean-build.log`, `execution.log`; criterion-by-criterion machine-readable results: `evaluation-results.json`; deficiency/limitation register: `identified-deficiencies.md`.
