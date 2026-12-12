# FIN-BOUND-002B-R1 — Deficiency register

No remediation was performed. Statuses below distinguish the original findings from additional acceptance-evidence gaps.

## F002B-01 — Original missing failure-record evidence: closed; R1 timestamp criterion partial

`tests/AgentEvaluationTests/Usage/ProcessingTierCompositionIntegrationTests.cs:236-287,380-428` now checks both actual-composition HTTP failure cases against the application's resolved `IUsageRecorder`. Each test creates its own `WebApplicationFactory<Program>`, makes one call, sees `ClientResultException`, observes one synthetic request, and asserts exactly one failed record with the requested ID, identity, status, streaming, error, token-null and usage-data fields. Single-call/single-record correlation is established by isolation and cardinality, not by comparing a request ID with an HTTP header. Both tests passed. The original F002B-01 gap — no actual-composition failure-record assertion — is **closed**.

**R1-01 — Timestamp assertion incomplete (Partial).** The shared helper only asserts `CompletedAt >= StartedAt` and `Duration >= TimeSpan.Zero`; two default `DateTimeOffset` values satisfy the timestamp comparison. It does not assert non-default/valid timestamps or bound them to the call. `src/Agents.Runtime/Middleware/UsageTrackingChatClient.cs:33-35,100-102,278-293` uses UTC clock values, which supports the implementation but does not make the requested explicit test assertion present. Thus the stricter R1 assertion criterion is not fully met despite the original F002B-01 closure.

## F002B-02 — Policy ownership move incomplete (Failed / open)

- `src/Organization.Application/Services/Financial/OutputTokenLimitPolicy.cs:1-3` contains the policy, but its namespace remains `AI.OpenAI.Middleware`, not an Application-owned namespace.
- `src/AI.OpenAI/Middleware/OutputTokenLimitPolicy.cs:1-3` still contains a second, identical source declaration. `src/AI.OpenAI/AI.OpenAI.csproj:9-10` excludes the old file from compilation; it has not been removed. Only one declaration is compiled in the normal build, but two declarations exist in the source tree.
- `AI.OpenAI.csproj:21-23` correctly references Application and Contracts; Application has no OpenAI SDK package reference, and the captured project graph is acyclic. The host still registers maximum 2048 and tests pass. Those successes do not satisfy the explicit single-declaration, removal and namespace requirements. F002B-02 is **not closed**.

## F002B-05 — Different production and test SDK graph (investigated; behavioral parity unverified)

The standalone WebAPI and adapter graphs resolve `System.ClientModel 1.15.0`. Tests resolve 1.16.0 because the direct test reference `Microsoft.Agents.AI.OpenAI 1.28.0` requires `System.ClientModel >= 1.16.0`. Runtime host tracing selects 1.16.0 for the test process. Relevant installed API documentation matches, but equivalence of retry and pipeline implementation behavior was not established. See `dependency-version-assessment.md` for exact paths and evidence. This blocks an unconditional production-runtime retry verification claim unless separately verified or accepted by the responsible owner; no package alignment is prescribed as the sole remedy.

## F002B-03 / F002B-04 — Still out of scope

Live service-side enforcement and billing were not tested. SDK retry policy/handler-send counts are not transport-wide, provider-side, billable, or execution-wide request bounds. Existing native/raw access, transport replacement, post-validation request mutation, unsupported billing features, missing billable input bounds, incomplete billing coverage and lack of atomic budget enforcement remain unresolved. No spending authorization is implied.
