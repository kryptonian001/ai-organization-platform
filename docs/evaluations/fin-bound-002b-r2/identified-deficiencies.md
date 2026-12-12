# FIN-BOUND-002B-R2 — Deficiency disposition

## R1-01 — Closed

`tests/AgentEvaluationTests/Usage/ProcessingTierCompositionIntegrationTests.cs:380-436` explicitly asserts `StartedAt` and `CompletedAt` are each not `default(DateTimeOffset)`, then retains timestamp ordering and nonnegative duration. BND2B-020/021 use this helper and passed. These checks do not prove exact wall-clock accuracy.

## F002B-01 — Remains closed

The same helper retains single record, nonempty request GUID, SRE, OpenAI, requested `gpt-6-luna`, Standard tier, failed status, correct streaming indicator, `ClientResultException`, null token counts, and false usage/completeness assertions. BND2B-020/021 (`ProcessingTierCompositionIntegrationTests.cs:236-287`) each use actual `WebApplicationFactory<Program>` composition and its `IUsageRecorder`, assert one synthetic HTTP send and provider exception, and pass. Correlation is by isolated host and one invocation/send/record, not by comparing IDs to a provider header.

## F002B-02 — Partially remediated, open

Only the Application policy source remains, its namespace is `Organization.Application.Services.Financial`, and the old adapter policy source is physically absent. Adapter-to-Application project reference, provider-independent Application package graph, acyclic project references, policy behavior and 2048 host maximum are supported by inspection and tests. However, the obsolete `<Compile Remove="Middleware\OutputTokenLimitPolicy.cs" />` still exists at `src/AI.OpenAI/AI.OpenAI.csproj:8-11`. The R2 acceptance criterion requires that entry to be removed; therefore F002B-02 is **not fully closed**, even though the remaining entry refers to a nonexistent file and the build succeeds. No remediation was performed.

## F002B-05 — Investigated; behavior unverified

Standalone production WebAPI and AI.OpenAI resolve `System.ClientModel 1.15.0`, while the test graph resolves 1.16.0 through `Microsoft.Agents.AI.OpenAI 1.28.0`. No static test use of that package's APIs was identified, so it appears a candidate for removal, but safe removal and resulting graph are unverified without a developer-approved change and tests. API documentation similarity is not behavioral equivalence. Detailed evidence and options A/B/C are in `test-dependency-usage-assessment.md`. This remains a blocker to an unconditional claim that retry behavior was synthetically verified under the standalone production graph unless appropriate evidence is obtained or the owner explicitly accepts the risk.

## Previously documented scope boundaries

F002B-03/F002B-04 remain outside remediation: live-provider behavior and billing are not verified; SDK handler sends do not establish transport-wide or execution-wide request limits. Complete mediation, verified billable input bounds, complete billing coverage and atomic budget enforcement are not established. Existing native/raw requests, transport replacement, request mutation and unsupported billing features remain outside this evaluation.
