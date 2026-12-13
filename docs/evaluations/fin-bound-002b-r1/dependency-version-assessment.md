# FIN-BOUND-002B-R1 — System.ClientModel version assessment

## Resolved dependency paths

The read-only `dotnet nuget why <project> System.ClientModel` output for all three projects is preserved in `nuget-why-success.txt`. The initial attempt with `--force-english-output` failed because the installed command rejected that option; `nuget-why.txt` preserves the failure and the successful commands omitted it. No package changes or restores were made.

- **Production WebAPI:** `Agents.WebAPI` -> `AI.OpenAI` -> `OpenAI 2.14.0` -> `System.ClientModel 1.15.0` (minimum 1.15.0). Another path runs through `Microsoft.Extensions.AI.OpenAI 10.11.0` -> `OpenAI 2.14.0`. WebAPI's `Microsoft.Agents.AI.DevUI 1.13.0-preview.260703.1` and `Microsoft.Agents.AI.Hosting.OpenAI 1.13.0-alpha.260703.1` also contribute dependency paths; their System.ClientModel minimum is 1.14.0.
- **Standalone adapter:** `AI.OpenAI` -> `OpenAI 2.14.0` -> `System.ClientModel 1.15.0` (minimum 1.15.0); `Microsoft.Extensions.AI.OpenAI 10.11.0` also depends on OpenAI.
- **Test execution:** `AgentEvaluationTests` directly references `Microsoft.Agents.AI.OpenAI 1.28.0` (`tests/AgentEvaluationTests/AgentEvaluationTests.csproj:12-13`), which directly requires `System.ClientModel >= 1.16.0`. The test graph resolves **1.16.0** across the other OpenAI paths as well. This is the exact dependency introducing the higher minimum.

`assets-api-comparison.txt` records the versions from each `obj/project.assets.json`, WebAPI and test `.deps.json`, and product versions from the copied DLLs. WebAPI/adapter assets resolve 1.15.0; test assets resolve 1.16.0. In a separate deterministic trace run, `host-trace.log:4122,4341,5924-5926` shows the test `.deps.json`, System.ClientModel 1.16.0, and the test output DLL selected as a trusted platform assembly. This demonstrates host resolution for the test process; it is not a trace of a production deployment.

## API and behavioral comparison

The installed `net10.0` XML API documentation was compared for member identifiers containing `ClientRetryPolicy`, `ClientPipelineOptions`, `ClientPipeline`, `PipelineTransport`, or `HttpClientPipelineTransport`. Both versions document 65 matching members; their member-name sets and corresponding XML documentation bodies match. `assets-api-comparison.txt` records the member-name comparison. Both projects compile with the APIs used by the provider factory, including `ClientRetryPolicy(0)` and custom transport. The test suite proves the exercised synthetic behavior for **1.16.0**.

Identical documented signatures and descriptions do **not** prove binary/implementation equivalence, retry timing, HTTP response classification, pipeline ordering, transport behavior, or zero-retry behavior under 1.15.0. These behaviors were not independently exercised in the standalone production dependency graph. **Behavioral equivalence is unverified.** No inference about untested APIs is made from the limited XML comparison.

## Disposition

F002B-05 is **investigated but not behaviorally closed**. A package version change or alignment is not shown to be the only necessary remedy: an equivalent approved synthetic verification using the production graph, or a separately reviewed dependency-alignment decision, could address the uncertainty. Do not silently align or change versions as part of this evaluation.

The discrepancy is a **closure-evidence blocker for an unconditional claim that application retry behavior was verified under its standalone production runtime graph**, unless the responsible owner explicitly accepts this documented residual risk. FIN-BOUND-002C planning or independent implementation may begin, but it must not rely on unverified parity or claim this gap resolved; any 002C acceptance dependent on the production SDK/pipeline must verify the applicable graph or explicitly disposition the risk. F002B-02 and the R1 timestamp assertion gap also remain open separately.
