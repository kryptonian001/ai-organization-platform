# FIN-BOUND-002B-R2 — Test dependency usage assessment

## Scope and method

Read-only inspection covered all 44 test `.cs` files outside generated `bin`/`obj`, the test project and generated restore/runtime assets, installed package XML documentation, and compiled assembly references. `source-usage-inventory.txt` records the source files and searches; `package-api-members.txt` inventories the installed package's documented API; `package-assets.txt`, `assembly-reference-inventory.txt`, and `dependency-inventory.txt` preserve the other evidence. No dependency was removed, upgraded, downgraded or experimentally modified.

## Package-owned APIs and actual use

The installed `Microsoft.Agents.AI.OpenAI` 1.28.0 assembly documents, among other APIs, `Microsoft.Agents.AI.AgentResponseExtensions.AsOpenAIChatCompletion`/`AsOpenAIResponse`, `Microsoft.Agents.AI.AIAgentWithOpenAIExtensions` native-OpenAI `RunAsync`/`RunStreamingAsync` overloads, `OpenAI.Chat.OpenAIChatClientExtensions.AsAIAgent`, and `OpenAI.Responses.OpenAIResponseClientExtensions.AsAIAgent`/`AsIChatClientWithStoredOutputDisabled`. These extension classes span namespaces also used by other packages, so a namespace-only search would be insufficient.

**Actual direct uses identified in test sources or static test-assembly references: none.** Search of the test sources for these package-specific type/member names and common explicit dynamic-loading indicators found no matches. The compiled `AgentEvaluationTests.dll` has no assembly reference to `Microsoft.Agents.AI.OpenAI`; its references do include `Microsoft.Agents.AI`, `Microsoft.Extensions.AI.OpenAI`, `OpenAI`, and `System.ClientModel`. The same assembly-reference inspection of the solution assemblies copied into test output found no static references to `Microsoft.Agents.AI.OpenAI`. This is evidence against static use, not proof against all indirect/runtime loading or effects of package-provided transitive assets.

The observed adjacent uses are distinct:

- `tests/AgentEvaluationTests/Usage/OpenAIProcessingTierTests.cs:22-26` constructs a native `OpenAI.Chat.ChatClient` with a synthetic handler and calls `AsIChatClient`; this adapter belongs to `Microsoft.Extensions.AI.OpenAI`, not the `AsAIAgent` extension in the evaluated package. Compiled assembly references corroborate the adapter dependency.
- `tests/AgentEvaluationTests/Usage/ProcessingTierCompositionIntegrationTests.cs:126-129,152-162` and `tests/AgentEvaluationTests/Usage/FunctionInvocationUsageTests.cs:106-123` use framework `AIAgent`/`ChatClientAgent` with `Microsoft.Extensions.AI.IChatClient`, not the package's native OpenAI message/response-item overloads or `AsAIAgent`.
- `tests/AgentEvaluationTests/Financial/OpenAIRetryPolicyTests.cs:26-36,65-75` constructs native SDK clients with synthetic HTTP transport; it uses `OpenAI` and `System.ClientModel`, not the Agents OpenAI extension package.
- Application composition uses the separate `AI.OpenAI` project adapter (`src/AI.OpenAI/OpenAIServiceCollectionExtensions.cs:53-85`) and does not construct an agent through this test package.

## Restore, transitive assets and runtime limits

`tests/AgentEvaluationTests/AgentEvaluationTests.csproj:19` directly references `Microsoft.Agents.AI.OpenAI` 1.28.0. `tests/AgentEvaluationTests/obj/project.assets.json` lists its compile and runtime DLL plus dependencies including `Microsoft.Agents.AI`, `Microsoft.Extensions.AI.OpenAI`, `OpenAI` and `System.ClientModel >= 1.16.0`. No other package in the resolved test target lists this package as its direct dependency; this is a property of the current restore graph, not a prediction of a changed graph. Its DLL appears as a runtime asset in test `.deps.json`; presence in `.deps.json` does not prove that the DLL was loaded or used by a test. No assembly-load trace for this particular package was collected.

Current `dotnet nuget why` and assets resolve `System.ClientModel` 1.15.0 in standalone WebAPI and AI.OpenAI, versus 1.16.0 in tests. Exact higher-version path: `AgentEvaluationTests` -> direct `Microsoft.Agents.AI.OpenAI 1.28.0` -> `System.ClientModel >= 1.16.0`. WebAPI/adapter path: `OpenAI 2.14.0` -> `System.ClientModel >= 1.15.0`. The previous R1 host trace resolved the test DLL at 1.16.0; current test assets and copied DLL are consistent. The R1 API comparison found the relevant documented retry/pipeline/transport members and descriptions matched, but no behavioral equivalence was established.

**Conclusion:** the direct package appears a candidate for removal, given no identified static API use. **Safe removal and the resulting transitive dependency graph are unverified** without developer-approved modification, restore, build and test. Dynamic or indirect runtime use is not excluded by this read-only analysis. It is not established that removing it alone will necessarily make the test graph resolve 1.15.0.

## Options for developer decision

A. **If unnecessary:** review removal of the direct reference, then restore and inspect all resolved compile/runtime assets, build, and rerun the complete named deterministic suite, including synthetic composition and retry tests. Verify the resulting System.ClientModel graph and required transitive dependencies rather than assuming them.

B. **If required:** consider explicit, reviewed dependency alignment of production and test graphs, subject to compatibility, support and security review; verify actual resolved versions and full synthetic regressions. Do not select an upgrade or downgrade here.

C. **If alignment is undesirable:** run isolated, deterministic synthetic application-composition and retry tests using the actual standalone production dependency graph and verify that the process resolves/loads the intended System.ClientModel version. Exercise 500/503 and retry-enabled host options, preserve test evidence, and keep transport/provider/billing limitations explicit.

No option has been selected or implemented. F002B-05 remains an unverified production-runtime evidence gap unless appropriate evidence is obtained or the responsible owner explicitly accepts the risk.
