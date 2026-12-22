# RUN-009 — Independent Acceptance Evaluation

**Disposition:** **RECOMMEND QUALIFIED FEASIBILITY ACCEPTANCE; HUMAN PROVIDER-SELECTION APPROVAL REQUIRED**
**Review date:** 2026-12-21
**Repository:** `kryptonian001/ai-organization-platform`
**Branch:** `feature/RUN-009`
**Issue:** [#43 — RUN-009 Provider Selection and Execution Routing](https://github.com/kryptonian001/ai-organization-platform/issues/43)
**Related future implementation:** [#88 — EXP-003 Ollama Provider Integration](https://github.com/kryptonian001/ai-organization-platform/issues/88)
**Exact application revision reviewed:** `d558744e158d07c3615963a670c02674a8a69d56`
**Accepted regression baseline:** 1,456 passing instances (baseline CI reference supplied as #189).

## Decision

The evidence supports accepting **qualified feasibility** of Ollama with `qwen3:8b-q4_K_M` as the recommended initial local MVP route, using the existing MAF and `IChatClient` architecture. Preserve the existing OpenAI implementation and defer dynamic routing.

This acceptance is limited to the architecture and feasibility recommendation. It does **not** approve the provider selection on behalf of the human owner, authorize Ollama as a production provider, activate live inference, relax an allowlist, or approve merging/closing either issue. Human approval must come first; implementation and production eligibility remain gated by EXP-003 and its independent acceptance.

## Exact revision and change boundary

- Application source revision evaluated: `d558744e158d07c3615963a670c02674a8a69d56` (`feature/RUN-009`), the merge of RUN-008-R1.
- Repository status before authoring these evaluation documents: clean; branch matched `origin/feature/RUN-009`.
- This assessment makes no production, test, provider-policy, dependency, or configuration changes. Only the two authorized evaluation documents are in scope.
- No deterministic tests were added merely to duplicate the existing baseline. No live external inference or billable provider request was made.

## Independent evidence review

| Evidence | Independent inspection / reproduction | Finding and boundary |
|---|---|---|
| Developer PowerShell probes | Inspected `scripts/Ollama_Setting.ps1` and `scripts/Experiment_4.ps1` through `Experiment_10.ps1`. | The scripts specify local endpoint/context/cloud settings and the scenarios/prompts. They do not contain the captured model outputs or reported performance values. |
| Disposable MAF probe | Inspected `C:\Users\josep\source\repos\MAF_Experiment\MAF_Experiment\MAF_Experiment\Program.cs` and `.csproj`; existing binary/dependency outputs were present. | Source shows MAF over `IChatClient`, `RunAsync<T>`, an `AIFunctionFactory` callback, two sessions, cancellation calls, and a probe-specific loopback handler. Existing binaries do not establish inference outcomes or execution against the exact source. |
| Reported local results | Compared the task-supplied findings with the inspected prompt/source structure. | Environment, timing, observed model responses, and probe outcomes are classified as developer-reported, not independently reproduced; no separate captured output transcript was located in the inspected script/project scope. All adverse results are retained in the assessment. |
| Production composition | Inspected `src/Agents.WebAPI/Program.cs`, `src/AI.OpenAI/OpenAIServiceCollectionExtensions.cs`, provider project declarations, and existing MAF architecture documentation. | Existing production composition is an OpenAI-specific, policy/identity/usage-governed path through keyed `IChatClient`; the disposable Ollama client is not registered there. Compatibility evidence does not justify bypassing or replacing those controls. |
| Regression CI | Inspected the workflow run, downloaded its artifact, reran the repository's comparator against its baseline/current CTRF files, and checked test-instance counters. | Exact-source CI succeeded; both baseline and current contained 1,456 passing test instances and the comparator found no lost passing instances or multiplicities. This verifies repository regression tests, not Ollama behavior. |

## Reported experimental observations

The following results are preserved as developer-reported rather than independently verified measurements or outputs:

- Environment: NVIDIA RTX 2080 Ti with 11 GiB VRAM, compute capability 7.5; Ollama 0.40.25; `qwen3:8b-q4_K_M`; model size 5.6 GB while loaded; 100% GPU allocation; configured 4,096-token context; cloud features disabled/local-only intent; loopback binding `127.0.0.1:11434`.
- Performance: SRE 80.08 tokens/sec; SoftwareEngineer 81.23 tokens/sec; QAEngineer 80.36 tokens/sec; CTO 79.61 tokens/sec.
- Reported compatibility: native local inference, structured JSON, native tool calling plus synthetic tool-result processing, MAF 1.28.0, OpenAI SDK 2.14.0 and Microsoft.Extensions.AI adapter, strongly typed MAF responses, one synthetic function invocation in the exercised function-loop case, independent session retention/isolation in the exercised scenarios, client-facing cancellation exceptions, and loopback-only destinations observed in the disposable probe.

The assessed revision itself establishes that production code currently composes OpenAI clients; the experiments do not establish that Ollama has been integrated into or authorized by production composition.

## Findings and qualifications

1. **Feasibility path exists — qualified pass.** The inspected disposable source demonstrates a plausible route through existing MAF and `IChatClient`/OpenAI adapter mechanisms. It establishes neither production integration nor general provider equivalence.
2. **Quality and evidence limits — material qualification.** The initial SRE fabricated verified findings; a governed structured response corrected that behavior only in the tested scenario. The SoftwareEngineer produced an appropriate small correction by source inspection, but generated code was not independently compiled or executed. QA found two of three seeded defects in its first experiment and one of three in its second, with false positives. Monitoring responses made unsupported latency/client-network conclusions. The CTO generated an ambiguous deployment instruction despite denying production deployment authorization.
3. **Cancellation is not transmission or server-stop evidence.** A pre-cancelled MAF operation reached the transport handler before cancellation was observed, so zero downstream transmission is not established. Client-side cancellation exceptions do not prove immediate server-side inference termination.
4. **Isolation is narrowly scoped.** Session retention/isolation and one function invocation were observed in limited cases only. The disposable loopback guard and local configuration do not prove complete application/host network isolation or independent zero-billing verification.
5. **Governance remains outstanding.** Prompts, structured schemas, MAF, and the disposable transport handler do not provide production authorization. Production governance integration and provider-specific review remain prerequisites.
6. **Recommendation is not authorization.** The suggested route is one fixed local provider/model; retain current OpenAI behavior and defer dynamic routing. Do not register Ollama in the production composition root before human selection approval and approved EXP-003 implementation/evaluation.

## Regression comparison

- Accepted baseline required by RUN-009: **1,456 passing instances**.
- Exact-source CI: [run 50950195271](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50950195271), `Continuous integration`, head SHA `d558744e158d07c3615963a670c02674a8a69d56`.
- Workflow-selected baseline commit: `84e7847c1c257cca45c891219f5f8d036fb5fd85`.
- Workflow uses the repository's isolated-dotnet test path for discovery and both test executions; the workflow build and dependency restore occur separately from the isolated test executions.
- Baseline: **1,456 tests; 1,456 passed; 0 failed; 0 skipped**.
- Current: **1,456 tests; 1,456 passed; 0 failed; 0 skipped**.
- Unique test names: 1,455 on each side; the one duplicate execution-name multiplicity was retained.
- Independent artifact comparison: **No previously passing tests regressed or disappeared; all 1,456 passing instances and their multiplicities were preserved; no new passing instances were added.**
- Complete solution build: succeeded for baseline and current, each with **34 warnings and 0 errors**.
- No tests were weakened, no tests or dependencies were changed, and no provider inference request was made.

The supplied baseline label “CI #189” could not be resolved by GitHub CLI as an Actions run, issue, or pull request. The regression conclusion above therefore cites the actual exact-SHA workflow run and its downloadable artifact, while retaining 1,456 as the accepted baseline specified for this evaluation. That run selected the preceding RUN-008 revision as baseline and compared its complete 1,456-instance passing inventory against the evaluated revision.

## Prerequisites and next steps

Before any provider implementation or activation:

- Obtain explicit human approval of Ollama/Qwen3 as the selected local MVP route.
- Keep EXP-003 (#88) separate and implement only under its approved scope; the current evaluation does not authorize implementation.
- Preserve the existing OpenAI provider path, model/tier restrictions, transport gate, identity binding, usage/financial accounting and other established controls. Do not relax provider allowlists or add alternate raw client paths.
- Design and independently test a provider-specific local integration, including enforceable authorization, loopback/egress/cloud controls, sensitive-data handling, cancellation/resource limits, correlated usage/audit evidence, and failure behavior.
- Independently address the reported quality failures and evaluate generated code rather than trusting model assertions or prompts.
- Re-run isolated CI for the EXP-003 implementation and preserve all then-accepted baseline instances. Do not use live external inference or incur billable API requests without separate authorization.
- Require independent EXP-003 acceptance before any later production-provider authorization decision.

## Final acceptance recommendation

**Recommend qualified feasibility acceptance and human review of the provider-selection recommendation.** Ollama with `qwen3:8b-q4_K_M` is a reasonable initial local MVP candidate through existing MAF/`IChatClient` architecture, but the evidence is limited and includes significant unfavorable model behavior. Keep the existing OpenAI implementation, defer dynamic routing, and do not represent Ollama as an authorized production provider until human selection approval and governed EXP-003 implementation and evaluation are complete.

Await human approval. Do not merge or close #43 or #88 based on this independent acceptance recommendation.
