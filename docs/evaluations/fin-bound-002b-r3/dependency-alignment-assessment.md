# FIN-BOUND-002B-R3 — Dependency alignment assessment

## Remediation

The direct `Microsoft.Agents.AI.OpenAI` package reference has been removed from `tests/AgentEvaluationTests/AgentEvaluationTests.csproj`. A workspace package-reference/search check found no remaining `Microsoft.Agents.AI.OpenAI` reference in project, assets or source configuration. No package change was made by this evaluation.

## Resolved and loaded versions

| Project/runtime target | System.ClientModel assets | deps/runtime | DLL product version |
|---|---|---|---|
| Agents.WebAPI | 1.15.0 | 1.15.0 | 1.15.0+6366473d5584b140bda80ddd1120c2f67e5d2658 |
| AI.OpenAI | 1.15.0 | 1.15.0 via WebAPI/test graph | 1.15.0 product in output |
| AgentEvaluationTests | 1.15.0 | 1.15.0 | 1.15.0+... loaded from test output |

Exact evidence is preserved in `aligned-versions.txt`, `dependency-inventory.txt`, the three `obj/project.assets.json` files, the two runtime `.deps.json` files and `host-trace.log`. In the host trace, package processing and the test output `System.ClientModel.dll` resolve 1.15.0 and assembly version 1.15.0.0. The trace also contains an SDK/shared-framework 1.16.0 probe entry; it was not the test output assembly selected for the test runtime. The selected test TPA entry explicitly identifies test output `System.ClientModel.dll` at assembly/file 1.15.0.

## Dependency paths

Current `dotnet nuget why` shows `Agents.WebAPI` and `AI.OpenAI` resolve 1.15.0 through OpenAI 2.14.0 and Microsoft.Extensions.AI.OpenAI 10.11.0. AgentEvaluationTests now also resolves 1.15.0. Organization.Application has no System.ClientModel package path. The test project retains `Microsoft.Agents.AI` and `Microsoft.Agents.AI.Workflows`, but not `Microsoft.Agents.AI.OpenAI`.

This establishes aligned package declarations and observed runtime DLL selection. It does not claim every physical network, redirect, provider-side or process implementation behavior has been tested. The synthetic suite is the accepted deterministic evidence for SDK retry/pipeline behavior in this scope.

## Synthetic retry/transport verification

The suite passes existing tests for:

- Direct retryable statuses 408, 429, 500, 502, 503 and 504: exactly one synthetic send.
- Direct streaming 503: exactly one synthetic send.
- Actual application HTTP 500 nonstreaming: one send, provider exception and failed recorder entry.
- Actual application HTTP 503 streaming: one send, provider exception and failed recorder entry.
- Actual host options replacement supplying `ClientRetryPolicy(3)`: factory's zero-retry policy remains effective and only one send occurs.

These tests establish synthetic handler send counts and SDK behavior under the aligned test runtime. They do not establish transport-wide or provider billing counts.

## Remaining dependency/composition differences

Production and test graphs now match on System.ClientModel 1.15.0. Relevant package declarations outside that package may still differ by project references and framework composition, and test runtime includes test-host/Mvc.Testing dependencies absent from production. This evaluation found no relevant unresolved retry-capability version difference for FIN-BOUND-002B. F002B-05 is closed for the approved deterministic scope.

## Targeted R3 closure rerun

A fresh build and deterministic suite were run after the project-file cleanup. All 354 named executions passed and match the prior R3 inventory exactly; closure logs and TRX/JUnit/CTRF reports are under `test-results/closure-verification/`. The prior R3 records remain unchanged and preserved. The rerun confirms the aligned test runtime continues to exercise the retry and transport tests; it does not extend claims to live provider attempts or billing.
