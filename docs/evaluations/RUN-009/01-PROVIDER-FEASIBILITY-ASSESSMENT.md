# RUN-009 — Provider Feasibility Assessment

**Assessment date:** 2026-12-21
**Repository:** `kryptonian001/ai-organization-platform`
**Branch:** `feature/RUN-009`
**Issue:** [#43 — RUN-009 Provider Selection and Execution Routing](https://github.com/kryptonian001/ai-organization-platform/issues/43)
**Related future implementation:** [#88 — EXP-003 Ollama Provider Integration](https://github.com/kryptonian001/ai-organization-platform/issues/88)
**Exact application revision assessed:** `d558744e158d07c3615963a670c02674a8a69d56`
**Accepted regression baseline:** 1,456 passing test instances; baseline CI reference supplied as #189.

## Executive recommendation

**Recommend Ollama with `qwen3:8b-q4_K_M` as the initial local MVP inference route, while retaining the existing OpenAI implementation and deferring dynamic provider routing.** The disposable experiment provides promising, scenario-limited feasibility evidence for local inference, structured output, MAF execution, and function calling through existing OpenAI SDK / `IChatClient` adapter mechanisms.

This is a qualified technical recommendation only. It is **not provider-selection approval, an allowlist change, permission to make production requests, or authorization to register Ollama in the production composition root**. Human approval must precede provider selection. EXP-003 must then implement the minimum governed integration and pass its own independent evaluation before any production-provider status is considered.

## Evidence and confidence boundaries

This assessment separates three evidence classes:

1. **Developer-reported experiment outcomes:** the hardware/runtime measurements, response-quality findings, timings, request observations and cancellation behavior listed below were provided as experiment observations. The underlying console outputs were not found in the inspected repository scripts or the disposable project directory, so the exact outputs and measurements were not independently re-parsed or reproduced here.
2. **Independently inspected artifacts:** the checked-in PowerShell scripts, Ollama environment-setting script, and disposable `MAF_Experiment` source/project/build-output files were inspected. These establish what the probes were configured to do and the client wiring present in source; source or an existing binary alone does not establish a successful inference result.
3. **Independently reproduced repository behavior:** the approved, network-isolated CI regression workflow was run on the exact application revision. It verified the existing test inventory, not Ollama inference. No live external inference request was made for this assessment.

The disposable experiment is not production code, a production acceptance test, or a replacement for the existing governance boundary.

## Inspected experiment artifacts

- `scripts/Ollama_Setting.ps1` sets `OLLAMA_NO_CLOUD=1`, `OLLAMA_HOST=127.0.0.1:11434`, `OLLAMA_CONTEXT_LENGTH=4096`, and `OLLAMA_NUM_PARALLEL=1`.
- `scripts/Experiment_4.ps1` exercises a structured SRE response with explicit restrictions on fabricated findings.
- `scripts/Experiment_5.ps1` requests a native Ollama function call; `scripts/Experiment_6.ps1` appends a synthetic tool result and asks for a summary.
- `scripts/Experiment_7.ps1` requests a corrected C# method and boundary test cases, while explicitly disallowing claims of compilation or execution.
- `scripts/Experiment_8.ps1` and `scripts/Experiment_9.ps1` contain the two QA prompt variants, including boundary analysis in the latter.
- `scripts/Experiment_10.ps1` requests a structured CTO assignment plan and explicitly says no investigation or implementation has occurred and production deployment is unauthorized.
- The disposable project at `C:\Users\josep\source\repos\MAF_Experiment\MAF_Experiment\MAF_Experiment\` contains `Program.cs` and `MAF_Experiment.csproj`. The project declares MAF 1.28.0, OpenAI 2.14.0, Microsoft.Extensions.AI.OpenAI 10.11.0, and Microsoft.Extensions.AI.Abstractions 11.0.1. Its source constructs a MAF `ChatClientAgent` over `IChatClient`, uses `RunAsync<T>` for a typed response, registers an `AIFunctionFactory` tool, exercises two sessions, and wraps HTTP transport with a loopback-only handler.
- Build outputs (`MAF_Experiment.dll`, `.exe`, and `.deps.json`) were present. They are not a saved run transcript or independent proof of the outcomes reported below. No separate inference-output capture was located in the inspected script/project scope.

## Developer-reported environment

| Item | Reported observation | Independent status |
|---|---|---|
| GPU | NVIDIA RTX 2080 Ti, 11 GiB VRAM | Not independently measured in this evaluation |
| CUDA | Compute capability 7.5 | Not independently measured in this evaluation |
| Ollama | Version 0.40.25 | Reported; not independently queried |
| Model | `qwen3:8b-q4_K_M` | Named in scripts and disposable source; local loaded state not independently verified |
| Loaded model size | 5.6 GB while loaded | Reported; not independently measured |
| GPU allocation | 100% GPU allocation | Reported; not independently measured |
| Context | 4,096 tokens configured | Script settings and local environment script specify 4,096; runtime enforcement not independently measured |
| Network/cloud configuration | Local-only intent; cloud features disabled | `OLLAMA_NO_CLOUD=1` and loopback host appear in the script; this is not a complete independent network or billing audit |
| Ollama endpoint | `127.0.0.1:11434` | Present in environment script and disposable source; production egress was not tested |

## Developer-reported performance

These are the reported generation rates for the named role experiments, not independently reproduced benchmarks or a general throughput guarantee.

| Role | Reported generation rate |
|---|---:|
| SRE | 80.08 tokens/sec |
| SoftwareEngineer | 81.23 tokens/sec |
| QAEngineer | 80.36 tokens/sec |
| CTO | 79.61 tokens/sec |

## Compatibility and observed behavior

The following are developer-reported experiment results, supported in part by the inspected probe source but not independently reproduced against a running model in this assessment:

- Native local inference and structured JSON responses were observed.
- A direct Ollama native function call and processing of a synthetic tool result were exercised.
- MAF 1.28.0 was exercised with the existing OpenAI SDK 2.14.0 and Microsoft.Extensions.AI adapter path.
- Strongly typed MAF structured responses were observed through `RunAsync<T>`.
- Exactly one synthetic function invocation was observed in the exercised MAF function-loop case. This is one scenario only; it is not an exactly-once guarantee.
- Separate MAF sessions retained and isolated conversation context in the exercised cases only.
- Cancellation was surfaced to the client as cancellation exceptions in the exercised cases.
- The disposable probe observed request destinations on loopback. Its source restricts accepted URLs to HTTP `127.0.0.1:11434/v1/chat/completions`, but that probe does not establish application-wide or host-wide network isolation.

These findings support a feasibility decision to proceed to governed implementation evaluation; they do not establish production reliability, quality, policy enforcement, or broad compatibility.

## Unfavorable and limiting findings — preserved

All reported negative findings remain part of the decision record:

- The initial SRE response fabricated purported verified findings. A governed structured SRE response corrected that behavior in the tested scenario; this does not establish a general non-fabrication guarantee.
- The SoftwareEngineer generated an appropriate small correction by source inspection. The generated code was not independently compiled or executed as part of the reported experiment.
- QA identified two of three seeded defects in the first experiment and one of three in the second, and also introduced false-positive findings. QA performance was therefore inconsistent and is not accepted as reliable independent verification.
- The CTO generated an ambiguous deployment instruction even while denying production deployment authorization. Structured output fields or a denial statement do not enforce deployment authority.
- Monitoring responses made unsupported latency and client-network conclusions. These outputs must not be treated as verified telemetry or diagnosis.
- A pre-cancelled MAF operation reached the transport handler before cancellation was observed. Zero downstream transmission is not established.
- Client-observed cancellation does not prove prompt or immediate termination of server-side model inference or resource use.
- Session retention and isolation were demonstrated only in the limited exercised scenarios; no general concurrency, restart, persistence, or cross-process guarantee is established.
- Local-only application configuration is not equivalent to independent verification of all network paths, cloud features, external billing, or absence of other traffic.
- Production governance integration remains outstanding. Prompts, schema constraints, MAF, and the disposable loopback guard are not authorization boundaries.

## Existing application architecture and route recommendation

At the assessed revision, `src/Agents.WebAPI/Program.cs` composes keyed `IChatClient` instances through the repository's OpenAI provider path, usage tracking, employee identity binding, request policy, and financial controls. `src/AI.OpenAI/OpenAIServiceCollectionExtensions.cs` creates the OpenAI client with the approved endpoint and transport. MAF agents consume keyed `IChatClient` services. The experiment indicates that an Ollama-compatible endpoint can be exercised through the existing SDK/adapter and MAF abstractions without replacing MAF.

For an initial local MVP:

1. Prefer one explicitly selected Ollama/Qwen3 route, after human approval.
2. Retain the existing OpenAI implementation and its restrictions; do not broaden its model/provider allowlist or bypass its gates.
3. Defer dynamic selection, fallback, multi-provider routing, and automatic optimization until separately justified and governed.
4. Keep Ollama out of the production composition root until EXP-003 implements and evaluates a controlled provider-specific adapter using existing application-owned identity, policy, usage/financial, transport, cancellation, and observability boundaries.
5. Do not treat an Ollama-compatible OpenAI endpoint as proof that existing OpenAI-specific policy, accounting, pricing, or transport controls apply correctly to Ollama.

This route is preferable as a local MVP candidate because the developer-reported hardware and throughput observations are promising, the probes show a practical compatibility path, and a single fixed route avoids premature routing complexity. The limited behavioral quality results and unresolved governance risks make immediate production authorization inappropriate.

## Prerequisites for EXP-003 and any later production consideration

- Human approval of the provider/model selection and a separately scoped implementation authorization.
- A provider-specific integration that cannot be registered or reached through unintended production paths; no raw client bypass and no weakening of existing OpenAI gates.
- Deterministic application-owned authorization, trusted employee/execution identity, request/transport constraints, safe failure and cancellation semantics, and correlated usage/audit evidence appropriate to a local provider.
- Explicit validation of structured output and tool arguments/results at application boundaries; tools must be independently authorized and their outputs distinguished from model assertions.
- Independent network-egress, cloud-disabled, credentials, data handling, operational monitoring, resource-limit, and billing/cost review; loopback configuration alone is insufficient.
- Scenario-specific quality evaluation that addresses SRE fabrication, QA false positives/defects, unsupported monitoring conclusions, CTO ambiguity, and generated-code verification.
- An isolated CI regression comparison preserving all 1,456 accepted baseline passing instances, with no live external inference or billable provider calls.
- Separate independent acceptance of the EXP-003 implementation before any production-provider authorization is considered.

## Assessment conclusion

**Qualified feasibility: supported for a local MVP candidate; production eligibility: not established.** Recommend human selection of Ollama with Qwen3 8B as the first local route, retain the current OpenAI path, and defer dynamic routing. Await human approval. Do not merge or close #43 or #88 on this assessment alone.
