# EXP-003 — Independent acceptance evaluation

- **Disposition:** REJECT — TARGETED CORRECTION REQUIRED
- **Evaluation date:** 2026-12-22
- **Repository:** `kryptonian001/ai-organization-platform`
- **Issue:** #88 — EXP-003 Ollama Provider Integration
- **Branch:** `feature/EXP-003`
- **Evaluated implementation:** `bbdfafae6971714c643f0063c4d9bd9b1ae8c3d2`
- **Accepted baseline:** `1fb5605c80337b38ca318f559382e042b45f4a7c`
- **Independently dispatched CI:** [run #196 / ID 50983990607](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50983990607)
- **Baseline CI #193:** [run ID 50968457467](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50968457467)

## Decision summary

The exact implementation commit exists locally and remotely, is the checked-out branch head, and was pushed. The worktree was clean before this evaluation. Issue #88, ARCH-007, SEC-GOV-001, the accepted financial MVP decision, and both RUN-009 evaluation documents were inspected, together with the complete baseline-to-implementation diff and all six added test/support files. No live Ollama inference, OpenAI/provider request, or external expenditure was authorized or performed by the evaluator.

The solution builds at the exact implementation SHA with **zero errors**. The baseline and implementation each produce **34 warning identities**; the independent comparison found no new warning identities. This does not rescue the regression result: the independently dispatched isolated CI job was cancelled at the 30-minute job limit while running the current tests. The partial current output records **11 failing test instances**, and no current CTRF result, completed test total, or regression comparator output exists. Six of the failures (four configuration-host cases and both workflow cases) show the WebAPI test composition starting the OpenAI branch and failing on missing `OpenAI:Model`; several adapter tests attempted the loopback Ollama port and received connection refused rather than reaching their injected synthetic terminal.

Separately, source inspection found a raw-terminal bypass: the unguarded `OllamaTerminalFactory` is registered as a normal root DI service, and its public `Create()` returns a general-purpose `SocketsHttpHandler` outside the request gate. The adapter's `GetService` restrictions do not hide that root service. Nested tool-call arguments are checked only as non-null strings, not parsed as JSON. These leave acceptance criterion 9 unmet and criterion 10 incomplete. Targeted remediation and another exact-SHA network-isolated CI run are required before acceptance. No fixes are made in this evaluation.

## Preconditions and scope

| Precondition | Result | Evidence |
|---|---|---|
| Exact implementation SHA exists locally | PASS | `git cat-file -t` resolves the commit; `HEAD` is `bbdfafae6971714c643f0063c4d9bd9b1ae8c3d2`. |
| Exact implementation SHA exists remotely and is pushed | PASS | `origin/feature/EXP-003` resolves to the same SHA; GitHub workflow-dispatch run #196 also reports that exact head SHA. |
| Commit is on the requested branch and aligned | PASS | Checked-out branch `feature/EXP-003`; local and remote branch heads match. The implementation is a commit directly based on the accepted baseline. |
| Worktree clean before evaluation | PASS | `git status --short --branch` showed only the clean branch/upstream line. |
| Issue and architecture reviewed | PASS | Issue #88; `docs/evaluations/ARCH-007/01-MAF-ARCHITECTURE-DECISION.md`; `docs/evaluations/SEC-GOV-001/01-MINIMUM-AGENT-GOVERNANCE-ARCHITECTURE.md` and `02-INDEPENDENT-ARCHITECTURAL-ACCEPTANCE.md`; `docs/evaluations/FIN-BUDGET-001/F/01-FINAL-INDEPENDENT-FINANCIAL-MVP-ACCEPTANCE.md`. |
| Both RUN-009 evaluation documents reviewed | PASS | `docs/evaluations/RUN-009/01-PROVIDER-FEASIBILITY-ASSESSMENT.md` and `02-INDEPENDENT-ACCEPTANCE.md`. Their favorable feasibility recommendation is qualified; it is not production authorization. |
| Complete implementation/test diff reviewed | PASS | Full three-dot diff from `1fb5605c80337b38ca318f559382e042b45f4a7c` to `bbdfafae6971714c643f0063c4d9bd9b1ae8c3d2`: 19 files (13 production/project files and six new test/support files). `git diff --check` reported no whitespace errors. |

The supplied baseline CI identifier #193 was verified as successful run ID `50968457467`, whose head is the exact accepted baseline SHA. The accepted test artifact reports 1,456/1,456 passed, zero failed/skipped. Its artifact's comparator compares that run's accepted-baseline head against its prior commit, so this report uses the artifact's **current** result as the 1,456-instance baseline inventory rather than misrepresenting the earlier comparison as the EXP-003 comparison.

## Independent acceptance criteria matrix

Statuses distinguish source inspection and designed assertions from executed results. A criterion is not treated as behaviorally passed merely because code exists, a test is named, or the test was discovered.

| # | Criterion | Independent result | Evidence and qualification |
|---:|---|---|---|
| 1 | Default OpenAI composition and existing financial enforcement remain intact | **PASS — source; regression qualified** | `Program.cs` defaults missing `Inference:Provider` to `OpenAI` and retains the prior keyed OpenAI/financial registration and startup validation in the non-Ollama branch. Baseline CI #193 passed 1,456 tests. Current exact-SHA build succeeded, but current regression execution did not complete. |
| 2 | Ollama requires explicit provider selection, enablement, and Development environment | **PASS — source; composition tests unverified/failing** | `Program.cs` allows Ollama only when selected, `Inference:EnableLocalInference` is true, and `IsDevelopment()` is true. The positive local host tests failed to establish that they actually selected this branch in CI (see §Regression). |
| 3 | Invalid provider selection fails closed | **PASS — source; test assertion weak** | The provider switch throws for any value other than OpenAI/Ollama. `UnauthorizedProviderConfigurationFailsClosedWithoutDispatch` accepts any startup exception, so it can pass for unrelated configuration failures and does not prove the intended rejection reason. |
| 4 | OpenAI keyed-client registration cannot supersede local Ollama registration | **PASS — source; current host test unverified** | The production root registers one or the other branch. The local composition test counts one `IChatClient` keyed registration per agent, but its actual host did not pass in the partial CI output. |
| 5 | All four employees resolve through approved local keyed `IChatClient` composition | **NOT VERIFIED** | The registration code loops over all four employee keys and the composition test is appropriately aimed at the real `Program` host. However, the positive test failed during host startup with missing `OpenAI:Model`, and no completed current test result proves four successful resolutions. |
| 6 | Trusted employee, organization, execution, assignment, and initiating principal identities are enforced | **PARTIAL — source; synthetic execution incomplete** | `OllamaExecutionAdmission` checks active directory employee context, organization/work match, running lifecycle, trusted operator, purpose, registered role, and matching active assignment. The dedicated tests assert zero synthetic sends for denials and one for admissions. CI did not produce completed test results; direct factory wiring also defeats synthetic injection in some adapter tests. |
| 7 | Only `qwen3:8b-q4_K_M` is authorized | **PASS — source; execution unverified** | The adapter pins the model, rejects an incompatible `ChatOptions.ModelId`, and the serialized request gate checks the model. The intended transport test asserts the serialized model, but the complete current test run is unavailable. |
| 8 | Only POST to `http://127.0.0.1:11434/v1/chat/completions` is authorized | **PASS — source; execution unverified** | The gate checks absolute HTTP URI, host, port, exact path, no query/fragment/userinfo, and POST. The invalid-envelope test asserts no additional terminal send for its cases. |
| 9 | Redirects, proxies, unauthorized endpoints, model overrides, caller native factories, and raw-client access cannot bypass the gate | **FAIL — targeted security correction required** | Redirects and proxies are disabled; wrapper model/native options and selected `GetService` raw-client requests are rejected/hidden. But `AddOllamaProvider` registers public `OllamaTerminalFactory` in root DI; `Create()` returns an ungated general-purpose handler. An in-process consumer can resolve the factory and send independently of `OllamaRequestGateHandler`. The test only checks `client.GetService(...)`, not root service-provider reachability. |
| 10 | Nested assistant tool calls are validated and restricted to supported function-call structures | **PARTIAL** | The gate checks assistant role, array/object structure, function type, ID, function name, and string `arguments`; recursive duplicate-property checks do not inspect JSON embedded inside that string. Invalid/non-JSON serialized arguments pass this check. Tests include supported tool-loop payloads but do not assert rejection of malformed embedded argument JSON. |
| 11 | Request payload and output-token restrictions are enforced | **PASS — source/test design; execution unverified** | The gate caps buffered payload bytes and validates an exclusive positive output-token field at or below 2,048. Tests cover boundary and over-limit values with zero sends. No completed CI test result is available. |
| 12 | 32-request execution quota is shared across employees, atomic, and not refunded after dispatch failure | **PASS — source/test design; integration unverified** | One singleton quota is registered for the local composition; reservation is lock-protected and happens before terminal dispatch. Tests use two gates sharing one quota, assert exactly 32 terminal dispatches under 64 concurrent attempts, and verify failed dispatches are not refunded. The test does not independently demonstrate the actual WebAPI's cross-keyed employee composition because its full host test failed. |
| 13 | Pre-cancelled requests produce zero terminal sends | **SOURCE CORRECTION CONFIRMED; execution not fully established** | Both adapter entry points check cancellation before calling the inner client; the gate checks cancellation before validation and before send. The actual-MAF test asserts zero sends. RUN-009 had explicitly noted a pre-cancelled MAF operation reaching the handler; the implementation now has the guard. The independent CI did not produce a completed result artifact, so runtime correction is not claimed as independently passing. |
| 14 | In-flight and streaming cancellation propagate correctly | **PARTIAL / NOT VERIFIED** | Cancellation tokens and a 120-second client deadline are forwarded by the adapter. Synthetic tests cover an in-flight cancellation and stream cancellation. One streaming-cancellation test appears among the partial CI failures because it reached `127.0.0.1:11434` and received connection refused instead of the injected stream. No server-side inference or GPU-stop guarantee is established. |
| 15 | Provider failures do not trigger automatic retries or OpenAI fallback | **PASS — source; runtime test failed** | `ClientRetryPolicy(0)` disables SDK retries and only one provider is composed. A test expects one send after a 503, but the partial CI output shows its observed count was zero because the test used the default terminal and did not receive its synthetic 503. Thus the intended failure-path behavior is not independently verified by that test run. |
| 16 | Actual MAF agents support deterministic completion, structured responses, and function-tool round trips | **PARTIAL — test design valid, required execution absent** | Tests use real `ChatClientAgent`/MAF paths, structured `RunAsync<T>`, and a function round trip. The function test constructs a synthetic tool directly and demonstrates MAF plumbing, not authorization of real organizational tools. Current CI has no completed successful result for these tests; test registration ordering also sends some integration requests through the real loopback handler. |
| 17 | Actual authenticated incident and delegation endpoints preserve organizational governance | **NOT VERIFIED** | The WebAPI tests use authenticated HTTP clients and assert lifecycle, employee/assignment identity, audit, and usage. Both endpoint workflow tests failed in partial CI during host initialization (`Missing configuration: OpenAI:Model`); no actual endpoint behavior is accepted from those failures. |
| 18 | Usage records preserve identity and execution correlation for each underlying provider request | **PARTIAL — code/test design; execution failed** | `UsageTrackingChatClient` is applied per keyed client; tests assert per-call request IDs and employee/organization/execution/assignment correlation. The partial CI shows some such tests connecting to the real loopback port and failing, so those records do not establish successful synthetic provider-call correlation. |
| 19 | Missing usage remains unknown; local monetary costs are not fabricated | **PARTIAL — source; tests not passing** | Ollama composition omits cost calculators and its cost endpoint explicitly returns 422 when usage exists. A test checks missing token counts remain null, but that test failed with loopback connection refused in partial CI. No local monetary cost or verified operational cost is claimed. |
| 20 | Existing lifecycle, assignment, authentication, and audit protections remain intact | **PARTIAL — source; endpoint regression unavailable** | Development routes remain grouped under the existing operator authorization policy; workflow/delegation services and lifecycle store remain in use. The authenticated endpoint tests intended to verify the actual host failed during startup, so preservation under the new composition is not behaviorally established. |
| 21 | No unrelated production behavior or architectural boundary changed | **PASS WITH QUALIFICATION — source review** | Production diff is limited to provider composition, local provider/transport/admission, execution context, and the development cost response needed to avoid false local cost. OpenAI-only authorities remain in the OpenAI branch. The public raw transport factory is nevertheless an unintended boundary expansion described under criterion 9. |

## Test and security evaluation

### Test-file inspection and terminal-send evidence

All six added files were inspected: `SyntheticOllamaTransport.cs`, `OllamaExecutionAdmissionTests.cs`, `OllamaTransportTests.cs`, `OllamaConfigurationTests.cs`, `OllamaProviderIntegrationTests.cs`, and `OllamaWebApiWorkflowTests.cs`.

The test designs contain useful, measurable terminal assertions: denied execution/assignment scenarios and invalid request envelopes compare the send count before and after; pre-cancelled adapter/MAF calls assert zero; an authorized request asserts one; a provider 503 asserts one and no retry; and quota tests assert exactly 32 sends with the next attempt blocked. This is stronger than test-name or discovery evidence. However, the exact-SHA CI did not complete these tests, and its partial log establishes that the synthetic transport was not actually used in multiple adapter cases: `CreateServices` registers a synthetic `OllamaTerminalFactory` **before** `AddOllamaProvider`, which registers another factory afterward. The default Microsoft DI resolution returns the last registration. Partial CI records connection-refused errors at `127.0.0.1:11434`, and the 503 test expected one send but observed zero. The test fixture therefore does not reliably establish synthetic terminal behavior as written.

The configuration tests also clear and repopulate test-host configuration but the partial CI positive composition and workflow tests reach the OpenAI startup path and fail with `Missing configuration: OpenAI:Model`. At least one invalid-provider test accepts any exception, permitting an unrelated missing-setting exception to look like a fail-closed pass. These are test/composition evidence failures, not proof that the normal deployed environment variables cannot select Ollama. They require a corrected fixture and specific rejection assertions.

Partial current log contains these 11 failing instances (not a complete failure total):

- `OllamaConfigurationTests`: `LocalCompositionDoesNotExposeAnUnkeyedProviderOrUnknownAgentKey`, `LocalCompositionResolvesFourKeyedClientsWithoutOpenAIOrFinancialPolicies`, `UnauthorizedActualHostRequestHasZeroTerminalSends`, and `AuthenticatedLocalCostEndpointExplicitlyReportsUnavailableCost`.
- `OllamaWebApiWorkflowTests`: both actual incident and authenticated delegation workflows.
- `OllamaProviderIntegrationTests`: provider failure/no-retry, employee/assignment usage, successful streaming usage, missing usage, and streaming cancellation.

### Security/governance findings

1. **Ungated terminal factory is reachable from root DI (MEDIUM, high confidence).** `OllamaProviderExtensions.cs` adds `OllamaTerminalFactory` as a normal singleton; `OllamaTerminalFactory.Create()` returns a general-purpose handler without endpoint enforcement. The request gate is in the handler chain created by `OllamaChatClient`, not inside the factory. The adapter's `GetService` returning null for the factory does not prevent `IServiceProvider.GetRequiredService<OllamaTerminalFactory>()`. This contradicts the raw-client/transport non-bypass requirement. Recommended correction: make raw terminal construction inaccessible to ordinary consumers and ensure every possible transport instance must pass the same mandatory gate. Add a test against the actual composition root that proves no ungated handler/client can be resolved or used; do not rely only on `IChatClient.GetService` checks.
2. **Embedded tool arguments are not parsed (MEDIUM, medium-high confidence).** `ValidateToolCalls` requires an `arguments` string but does not parse the JSON text inside it. The outer duplicate-key walk treats that value as a scalar string. Malformed or duplicate-key embedded argument objects therefore are not rejected by this gate. Recommended correction: validate serialized arguments as a bounded JSON object with duplicate-member rejection, and add zero-terminal-send cases for malformed JSON, duplicates, and unsupported argument structure.
3. **Test fixture failure weakens security claims.** The current actual-host configuration failures and accidental loopback attempts prevent acceptance of the claimed zero-send and composition evidence. Ensure every denial is tested through the actual production gate with a synthetic terminal and assert exact expected denial plus unchanged send count. The current broad `ThrowsAnyAsync<Exception>`/`Record.Exception` checks can accept unrelated setup or serialization errors; retain zero-send assertions but also assert the intended exception/reason category.

No network exposure was observed from the actual CI test namespace: `.github/scripts/isolated-dotnet.sh` creates a fresh network namespace, enables loopback only, and rejects routes. The partial tests' `127.0.0.1:11434` connection attempts were refused. No live Ollama server response/inference occurred. This CI isolation evidence does not establish host-wide, application-runtime, or Ollama-server cloud egress restrictions.

## Independently dispatched CI and regression comparison

### Exact-SHA CI run

- Independently dispatched through the approved `Continuous integration` workflow as workflow-dispatch run **#196**, ID **50983990607**, head `bbdfafae6971714c643f0063c4d9bd9b1ae8c3d2`.
- `Select previous baseline` selected `1fb5605c80337b38ca318f559382e042b45f4a7c`, the accepted baseline SHA.
- Restore, both complete-solution builds, comparator self-tests, baseline/current discovery, and baseline test execution completed successfully.
- The current exact-SHA test step remained running until the workflow's 30-minute job limit and was cancelled; the run conclusion is `cancelled`. The current test step is `cancelled`; comparison was skipped. The artifact was retrieved and inspected.
- Artifact `ci-evidence-50983990607-1` includes selected baseline commit, both discovery files, baseline results/TRX/logs, and partial current `test-output.txt`. It has **no current `results.json`, no current TRX, and no `regression.txt`**.
- Therefore the exact-SHA implementation has **no completed independently observed full result**. Do not infer full test success, zero failures/skips, 1,504 passes, or baseline identity preservation.

### Focused and full regression results, inventory, and multiplicity

| Evidence | Independently observed result |
|---|---|
| Accepted baseline CI #193, run ID `50968457467`, head `1fb5605c80337b38ca318f559382e042b45f4a7c` | Successful run; its current CTRF artifact has 1,456 instances: 1,456 passed, 0 failed, 0 skipped. The actual result multiset contains 1,454 unique names, with two names having multiplicity 2. |
| CI #196 test discovery | Baseline: 1,448 discovered records; current: 1,496 records, a difference of 48 discovery records. Discovery count is not execution count; data-driven cases make the accepted executed inventory 1,456, not 1,448. |
| Expected current passing inventory | 1,504 (= 1,456 baseline instances + 48 expected new instances). **Not established**: the current run never emitted a complete results report. The 1,496 current discovery records do not prove 1,504 passing executions. |
| Partial current focused failures | 11 failed test instances are explicitly present in the partial run log; this is a minimum observed count, not the complete run total. Specific failures and fixture causes are listed above. |
| Focused suite rerun outside CI | Not performed. No unisolated local substitute was used; the required isolated workflow itself did not complete. |
| Baseline identity/multiplicity preservation | **Unverified for implementation SHA.** CI #196 has no current result multiset, so the comparator could not compare all 1,456 baseline identities/multiplicities against the implementation. |

### Build diagnostic comparison

The exact-SHA CI `Build complete solution` step succeeded for both selected baseline and implementation builds, each with **0 errors and 34 warnings**. Independently parsing the build logs by warning code and repository-relative source location yielded **34 unique warning identities per side, 0 new current identities, and 0 baseline identities missing**. This verifies build diagnostics only; it is not a test-pass result.

## Prior findings and evidence boundaries

- **Pre-cancelled dispatch finding from RUN-009:** RUN-009 explicitly recorded a pre-cancelled MAF operation reaching the transport handler. The current source checks cancellation before entering the inner client in both response methods and before terminal dispatch in the gate; the new MAF test asserts zero terminal sends. The correction is independently confirmed by source inspection and a test assertion, but the cancelled exact-SHA CI run provides no completed test result. It is therefore **not claimed as independently reproduced passing behavior**.
- **Provider/raw-client bypass concern:** the wrapper rejects caller-supplied native `RawRepresentationFactory` and its `GetService` does not expose the wrapped OpenAI `ChatClient` or HTTP client. This local correction is visible in source and its test. It does **not** close raw transport access because the actual root DI provider exposes `OllamaTerminalFactory`; criterion 9 remains failed.

Evidence classes are kept separate:

- **Source inspection:** exact baseline diff and current code paths listed above; establishes declared composition/guards, not execution correctness.
- **Deterministic synthetic test design:** six new test/support files provide fake terminal responses, request capture, lifecycle/usage assertions, and send-count checks. CI execution did not complete and several tests used the production terminal instead of their fake.
- **Independently reproduced results:** exact-SHA CI builds, discovery, baseline tests and partial current failure output; no complete current test execution.
- **Developer-reported experimental results:** RUN-009 reports local hardware/runtime, throughput, structured output, MAF compatibility and tool-call observations. These are not reproduced here. The RUN-009 documents also report fabricated SRE findings, inconsistent QA detection/false positives, unsupported monitoring conclusions, ambiguous CTO deployment language, and the pre-cancellation issue. All remain material model-quality qualifications.
- **Unverified live operation:** no live model inference, provider billing, production activation, server-side inference termination, GPU behavior, reliability envelope, or operational cost has been verified.

## Known limitations and unfavorable findings

- Quota, usage, lifecycle, employee directory, and audit state are in-memory/process-local. They are not restart-safe, durable, or coordinated across application processes/instances.
- The 4,096 context setting and `OLLAMA_NO_CLOUD=1` appear in the RUN-009 experiment configuration; server-side cloud disablement and runtime context enforcement were not independently verified. Production code does not establish an Ollama server-side context ceiling.
- A 120-second client deadline and cancellation propagation do not prove Ollama stops inference or GPU work. No GPU termination, resource reclamation, or server cancellation deadline was measured.
- No inference quality guarantee is implied. RUN-009's reported failures remain, including hallucinated SRE evidence, false-positive/missed QA defects, unsupported monitoring assertions, and ambiguous CTO wording.
- The synthetic MAF function round trip is not a deferred tool authorization system. Model-originated tool requests require deterministic authorization at actual tool/action boundaries before any real tool is enabled. No tool authority is approved by this evaluation.
- Local monetary cost is not computed; no fabricated cost is accepted. Returning 422 for the local cost endpoint is preferable to a false zero, but it does not measure operational electricity, hardware, or hosting cost.
- The CI network namespace demonstrates test-run external network isolation for that job only. It does not prove comprehensive network isolation of an activated Ollama service or production host.
- The partial CI accidentally attempted loopback requests to port 11434 due synthetic factory registration order; all reported attempts were refused. No live inference or external request resulted, and no API expenditure was incurred.

## Recommended disposition and required next action

**REJECT — TARGETED CORRECTION REQUIRED.** This is not a precondition block: the requested commit, branch, remote, baseline and documents were available and verified. Acceptance is withheld because (1) raw terminal construction can be resolved outside the transport gate, (2) embedded function arguments are not fully validated, (3) the synthetic integration fixture fails to inject its fake terminal and the WebAPI configuration tests do not establish the Ollama branch, and (4) the independently initiated exact-SHA CI run was cancelled with 11 observed failures and no complete passing/regression result.

Recommended targeted work for the implementation owner (not performed here): close root-DI raw transport access; parse and constrain embedded tool arguments; repair synthetic terminal and test-host configuration setup; replace broad exception assertions with expected fail-closed outcomes; then rerun the approved network-isolated CI on the corrected exact SHA and reconcile the complete 1,504+ passing instance multiset against the accepted 1,456 baseline. Maintain zero external/provider expenditure and do not activate Ollama.

This evaluation does not authorize implementation changes, merge, issue closure, live provider requests, production readiness, or provider activation. Await explicit human approval before any such action.
