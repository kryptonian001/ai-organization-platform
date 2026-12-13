# FIN-BOUND-002B-R3 — Deficiency disposition

## F002B-02 — Closed by targeted verification

**Historical R3 finding:** the initial R3 snapshot contained the obsolete compile exclusion and left this issue open. The subsequent targeted closure check found the entry absent from `src/AI.OpenAI/AI.OpenAI.csproj`; the old adapter policy source is also absent. A full source scan finds exactly one declaration, owned by `Organization.Application.Services.Financial` at `src/Organization.Application/Services/Financial/OutputTokenLimitPolicy.cs`. The host maximum remains 2048. Build and 354 named regression executions passed. Evidence: `build-closure-verification.log`, `test-closure-verification.log`, `closure-verification-reconciliation.txt`, and `closure-verification-executed-tests.txt`.

## F002B-05 — Closed

The direct `Microsoft.Agents.AI.OpenAI` package reference is absent from `AgentEvaluationTests.csproj`, and no package reference or project asset name exists in the workspace. WebAPI, AI.OpenAI and AgentEvaluationTests all resolve `System.ClientModel 1.15.0`. Asset, `.deps.json`, copied DLL and runtime host evidence agree. Existing retry and transport tests pass under 1.15.0, including direct one-send retryable statuses, streaming 503, actual-composition HTTP 500/503 failed usage records, and retry-policy-three host-option replacement. No test functionality loss was found in the deterministic suite.

## F002B-01 / R1-01 — Closed

Both BND2B-020 and BND2B-021 use actual application composition and the application `IUsageRecorder`; assert exactly one synthetic send and corresponding failed usage record; and pass the non-default, ordered timestamp and nonnegative-duration assertions.

## Preserved limitations

FIN-BOUND-002B-R3 does not establish live-provider enforcement or billing, complete provider/transport mediation, billable input-token bounds, complete billing coverage, execution-wide request limits, or atomic budget behavior. F002B-03/F002B-04 and existing raw SDK/native service discovery, replaceable transport, request-mutation and unsupported-billing limitations remain outside scope.
