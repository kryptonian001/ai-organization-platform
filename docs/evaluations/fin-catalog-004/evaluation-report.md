# FIN-CATALOG-004 — Independent verification

**Result: provider-neutral project package isolation is verified for the OpenAI-related packages inspected, but end-to-end provider isolation is not.** `Organization.Application`, `Agents.Runtime`, `Organization.Contracts`, and `Organization.Infrastructure` have no direct or transitive resolved packages named OpenAI, Microsoft.Extensions.AI.OpenAI, Microsoft.Agents.AI.OpenAI, Microsoft.Agents.AI.Hosting.OpenAI, or System.ClientModel. WebAPI still has provider-specific direct package dependencies and directly constructs an OpenAI client. Therefore, a requirement that all provider-specific dependencies and implementation be confined to `AI.OpenAI` is not met. No runtime model authorization is granted or evaluated here.

## Resolved dependencies

After the project manifests changed, all seven solution projects were restored from the **local NuGet package cache only**, with network package sources excluded and NuGet audit disabled. `dotnet package list --project src\AIOrganizationPlatform.slnx --include-transitive --no-restore --format json` produced the complete [direct and transitive resolved package inventory](resolved-dependencies.json), including exact versions for all solution projects. The provider-related subset is:

| Project | Direct provider-related packages | Transitive provider-related packages |
|---|---|---|
| `AI.OpenAI` | OpenAI 2.14.0; Microsoft.Extensions.AI.OpenAI 10.11.0 | System.ClientModel 1.15.0 |
| `Agents.WebAPI` | Microsoft.Agents.AI.Hosting.OpenAI 1.13.0-alpha.260703.1; Microsoft.Agents.AI.OpenAI 1.28.0 | Microsoft.Extensions.AI.OpenAI 10.11.0; OpenAI 2.14.0; System.ClientModel 1.16.0 |
| `Organization.Application` | None | None |
| `Agents.Runtime` | None | None |
| `Organization.Contracts` | None | None |
| `Organization.Infrastructure` | None | None |
| `AgentEvaluationTests` | Microsoft.Agents.AI.OpenAI 1.28.0 | Microsoft.Agents.AI.Hosting.OpenAI 1.13.0-alpha.260703.1; Microsoft.Extensions.AI.OpenAI 10.11.0; OpenAI 2.14.0; System.ClientModel 1.16.0 |

`dotnet nuget why` confirms WebAPI reaches OpenAI through `AI.OpenAI`, `Microsoft.Agents.AI.OpenAI`, `Microsoft.Agents.AI.Hosting.OpenAI`, and `Microsoft.Agents.AI.DevUI`. The provider-neutral projects' absence is a finding about the resolved package graph, not a process-wide isolation guarantee. The pending manifest change adds `Microsoft.Extensions.AI.OpenAI` 10.11.0 as a direct adapter dependency and removes four direct provider/hosting-related packages from `Organization.Application`; the resolved inventory distinguishes direct and transitive use and does not by itself establish authorization or historical upgrade policy.

## WebAPI source inspection

`src/Agents.WebAPI/Program.cs` lines 6, 12–13 and 25 import adapter middleware, `OpenAI`, `OpenAI.Chat`, and `System.ClientModel`. Lines 46–77 register `OpenAIClientOptions` and, for each employee, construct the SDK `ChatClient` with `ApiKeyCredential`, wrap it in `OpenAIProcessingTierChatClient`, then wrap it in `UsageTrackingChatClient`. Lines 101–120 resolve an effective pricing catalog for the configured OpenAI model/tier. This is actual provider-specific source and composition in WebAPI, not solely an adapter reference. `Agents.WebAPI.csproj` directly references both `Microsoft.Agents.AI.Hosting.OpenAI` and `Microsoft.Agents.AI.OpenAI`, in addition to the `AI.OpenAI` project reference. DevUI and OpenAI response/conversation endpoint registrations in Program.cs are commented out; their packages nevertheless remain in the graph.

## Solution build and full regression

```text
> dotnet restore src\AIOrganizationPlatform.slnx --source <local NuGet package cache> -p:NuGetAudit=false --ignore-failed-sources --verbosity:minimal
All seven projects restored from the local cache.

> dotnet build src\AIOrganizationPlatform.slnx --no-restore --verbosity:minimal
Build succeeded.
    1 Warning(s)  [CS8321: unused local function FormatStory]
    0 Error(s)

> dotnet test src\AIOrganizationPlatform.slnx --no-build --no-restore --report-xunit-trx --report-xunit-trx-filename execution.trx --results-directory docs\evaluations\fin-catalog-004
Test run summary: Passed!
  total: 249
  failed: 0
  succeeded: 249
  skipped: 0
  duration: 1s 634ms
```

The test command exited 0. Microsoft.Testing.Platform discovery lists 241 nodes and the TRX has 249 executions, including all 15 `FIN_CLOSE_001`–`FIN_CLOSE_011` cases passing. The named test `DelegationValidationTests.ExecuteAsync_InvalidPlan_RejectsBeforeEmployees` is discovered once and executed in nine parameterized rows, explaining the eight-count difference. [Discovery inventory](discovered-tests.txt) and [full named TRX execution results](execution.trx) are preserved.

A case-name comparison of this TRX with the independently captured FIN-CATALOG-003 249-case TRX found 249 names in each and zero differences. This establishes matching named cases against that 249-test baseline, not case-by-case preservation against an earlier 234-test historical inventory for which no named baseline was provided.

## Safety and scope

No application source, tests, dependencies, or application configuration were edited by this verification. No application listener was started and no external provider request or expenditure was authorized or made. Tests use in-process hosting and synthetic/rejecting provider transports; those transports are not a process-wide network sandbox.
