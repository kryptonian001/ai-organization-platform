# FIN-BOUND-002B-R2 — Final remediation evaluation

**Evaluation date:** 2026-12-10  
**Branch / HEAD:** `feature/fin-bound-002` / `f0250491a3afee7ef4457aa3073949bd88319872`  
**Determination:** **Not ready for unconditional closure.** R1-01 and the original F002B-01 are closed. F002B-02 is almost fully remediated, but its explicitly prohibited obsolete compile-exclusion entry remains. F002B-05's production/test dependency behavior remains unverified. Return control to the developer.

## Evaluation restrictions and evidence

The working tree was already dirty; the initial path inventory is `worktree-status.txt`. No production code, existing tests, dependencies or configuration were changed by this evaluation. No package restore/version change, commit, push or live AI provider request was made. Evidence artifacts are under `docs/evaluations/fin-bound-002b-r2/`. Installed SDK: 11.0.101 (`environment.log`). Synthetic test transports and guards were used. Observed external provider requests: **0**; API expenditure: **$0.00**. No independent host-wide network audit was collected, so the request observation is based on controlled test design, not a global network capture.

| Requirement | Status | Evidence |
|---|---|---|
| R1-01 explicit non-default start/end, order and duration checks | **Passed / closed** | Shared failed-record helper at `tests/AgentEvaluationTests/Usage/ProcessingTierCompositionIntegrationTests.cs:380-436`; both scenarios passed. |
| F002B-01 actual-composition failure recording | **Passed / remains closed** | BND2B-020/021 use actual host recorder, assert exception, one send and all previously requested failed-record fields. |
| F002B-02 policy location, single source, namespace and physical removal | **Passed** | One declaration at `src/Organization.Application/Services/Financial/OutputTokenLimitPolicy.cs:1-43`; prior adapter source physically absent. |
| F002B-02 removal of obsolete compile exclusion | **Failed / open** | `src/AI.OpenAI/AI.OpenAI.csproj:8-11` still contains `<Compile Remove="Middleware\OutputTokenLimitPolicy.cs" />`. Excluding a nonexistent file is not the requested removal of the entry. |
| F002B-05 dependency usage and parity | **Investigated; safe removal and parity unverified** | Direct test package has no identified static API use; test graph resolves 1.16.0 and production 1.15.0. No experimental package edit or production-graph synthetic run was made. |
| Build and named regression | **Passed** | 0 warnings/errors; 354 passed, 0 failed/skipped; all 354 prior named executions preserved, none added. |

## R1-01 and F002B-01

`ProcessingTierCompositionIntegrationTests.cs:22-50` builds an actual `WebApplicationFactory<Program>` using the synthetic host and handler. The 500 nonstreaming and 503 streaming cases at lines 236-287 each resolve SRE `IChatClient`, assert an observable `ClientResultException`, assert one handler send, and obtain the recorder from `factory.Services.GetRequiredService<IUsageRecorder>()`. `src/Agents.WebAPI/Program.cs:47-65,81-83` injects that singleton recorder into the composed usage wrapper. Each scenario creates its own host and invokes once; a single send and a single record are correlated by this isolation and cardinality, not an HTTP-header/record-ID equality check.

The shared helper (`ProcessingTierCompositionIntegrationTests.cs:380-436`) retains `Assert.Single`, nonempty request GUID, SRE role, OpenAI provider, requested `gpt-6-luna`, Standard tier, failed status, correct streaming flag, `ClientResultException`, null input/output/total/cached token counts, and false `HasUsageData`/`HasCompleteTokenCounts`. It now explicitly asserts each timestamp is not `default(DateTimeOffset)`, then retains `CompletedAt >= StartedAt` and nonnegative duration. BND2B-020/021 both passed as captured in `executed-tests.txt`. R1-01 is closed; F002B-01 remains closed. These assertions do not prove exact wall-clock accuracy.

## F002B-02

A source-tree declaration scan found exactly one `OutputTokenLimitPolicy`, at `src/Organization.Application/Services/Financial/OutputTokenLimitPolicy.cs:1-43`, in namespace `Organization.Application.Services.Financial`. `src/AI.OpenAI/Middleware/OutputTokenLimitPolicy.cs` is physically absent. References in adapter, host and tests import the Application namespace; the full solution builds. The policy still exposes an immutable maximum, rejects a nonpositive host maximum, defaults missing limits to the maximum, preserves allowed positive lower/equal values, and rejects nonpositive/excessive requests. Host registration remains `new OutputTokenLimitPolicy(maximumOutputTokens: 2048)` at `src/Agents.WebAPI/Program.cs:125`. Existing policy and application composition tests pass.

`src/AI.OpenAI/AI.OpenAI.csproj:21-23` references Application and Contracts. Application's project (`src/Organization.Application/Organization.Application.csproj:13-34`) has no direct OpenAI SDK dependency, and its resolved transitive inventory has no OpenAI or System.ClientModel package. `project-references.txt` shows no project cycle. However, the old `<Compile Remove="Middleware\OutputTokenLimitPolicy.cs" />` still exists at `AI.OpenAI.csproj:10`. Although it is harmless to the present build and is not hiding an existing file, the user explicitly requires its removal. Thus F002B-02 remains **partially remediated, open**.

## F002B-05 and test dependency

`tests/AgentEvaluationTests/AgentEvaluationTests.csproj:19` directly references `Microsoft.Agents.AI.OpenAI 1.28.0`; its restored dependency requires `System.ClientModel >= 1.16.0`. Standalone WebAPI and AI.OpenAI resolve 1.15.0 through `OpenAI 2.14.0`; test assets and copied runtime DLL resolve 1.16.0. `dependency-inventory.txt` contains the package inventories and `dotnet nuget why` paths.

Inspection of 44 test source files, package API documentation, generated assets, and compiled test/solution assembly references found **no direct static use** of `Microsoft.Agents.AI.OpenAI` APIs. Test `ChatClientAgent` uses the agent framework, `.AsIChatClient()` uses the M.E.AI OpenAI adapter, and native `ChatClient` belongs to OpenAI SDK. The package is a removal candidate, not proven safe to remove: transitive assets and indirect/dynamic use could matter. See `test-dependency-usage-assessment.md` for exact sources, limitations, and options to remove, align, or test the production graph without alignment. No package was modified and no equivalence between retry/pipeline behavior of 1.15.0 and 1.16.0 was established.

F002B-05 remains an unverified production-runtime evidence gap, not an identified confirmed behavior defect. A production-graph synthetic run or explicitly accepted risk is needed before an unconditional production-runtime retry verification claim.

## Build and regression

- `dotnet build src\AIOrganizationPlatform.slnx --no-restore --nologo --verbosity minimal` succeeded with **0 warnings and 0 errors** (`build.log`).
- Full deterministic Microsoft.Testing.Platform suite: **354 passed, 0 failed, 0 skipped**, runner duration **1.852 s** (`test-run.log` and `test-results/`).
- `regression-reconciliation.txt` compares the R2 TRX names with both R1 TRX and R1 named inventory: **354 baseline names preserved, zero missing, zero added**, and no discrepancies between the R1 inventories. Current named outcomes are in `executed-tests.txt`.
- Discovery listed 346; the previously documented nine-row `MemberData` theory is listed once but executes nine times, a net difference of eight (`discovered-tests.txt`).

## Remaining limits and final determination

Live provider enforcement and billing were not tested. No complete provider mediation, transport-wide attempt limit, execution-wide request limit, verified billable input-token bound, complete billing coverage or atomic budget enforcement is established. F002B-03/F002B-04 and documented native/raw request, transport replacement, request mutation and unsupported billing limitations remain in force.

**R1-01: closed. F002B-01: remains closed. F002B-02: open for the obsolete compile exclusion. F002B-05: investigate/disposition production-vs-test behavior before an unconditional retry claim; no package option selected. FIN-BOUND-002B: not ready for unconditional closure.** FIN-BOUND-002C may begin independent planning or implementation, but must not assume these unresolved items or pre-existing financial/transport limitations are closed. Return control to the developer.
