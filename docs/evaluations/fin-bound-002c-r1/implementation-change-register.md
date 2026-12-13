# FIN-BOUND-002C-R1 Implementation Change Register

Only R1 edits are described below. The repository worktree was already dirty at task start from prior FIN-BOUND-002C implementation/evaluation work; those unrelated edits were preserved. No dependencies, packages, configuration, or application policy values were changed during R1.

| File | Change | Pattern / design | Deficiency and evidence |
|---|---|---|---|
| `src/AI.OpenAI/Transport/OpenAIRequestGateHandler.cs` | Replaced stream acquisition with bounded `HttpContent.CopyToAsync`; added capped destination stream, request/content header and options snapshots, isolated outgoing envelope, declared-length consistency check, and validate-then-consume-before-send ordering. | Decorator/mandatory transport boundary; immutable request snapshot; bounded streaming; atomic one-use authorization. | F002C-02, -04; `GATE_R1_001`–`017`, `GATE_R1_027`, and focused size/framing/mutation regressions. |
| `src/AI.OpenAI/Transport/OpenAIRequestValidator.cs` | Corrected framing validation to inspect request-level Transfer-Encoding/Trailer only; content length is handled from content headers by the gate. | Protocol validation at the transport boundary. | F002C-02; canonical envelope and framing regression tests. |
| `src/Agents.Runtime/Context/ProviderRequestAuthorizationContext.cs` | After compare/exchange consumption, re-check expiry and revoke on expiration before returning success. | Atomic state transition with expiry validation. | F002C-04; expiration-at-consumption plus lifecycle tests. |
| `tests/AgentEvaluationTests/Security/OpenAIRequestGateTests.cs` | Strengthened existing rejection assertions with controlled reasons; preserved all test identities. | Behavior-focused regression assertions. | F002C-01/-02; existing `GATE_010`–`020`. |
| `tests/AgentEvaluationTests/Security/OpenAIRequestGateRemediationTests.cs` | Added 21 named executions covering canonical/foreign Host, JSON headers, 4 MiB and unknown-length cases, nested duplicate keys, image/audio/hosted tools, streaming mismatch, unknown root fields, exact outgoing bytes/envelope, URI fragment/user info, concurrent consumption, and snapshot/framing/Content-Length regressions. | Synthetic terminal-handler tests; deterministic barrier; exact request observation. | F002C-02/-04; `GATE_R1_001`–`017`, `GATE_R1_027`, and named `Extra` regressions. |
| `tests/AgentEvaluationTests/Security/ProviderRequestAuthorizationRemediationTests.cs` | Added five deterministic lifecycle executions for nested scope restoration, out-of-order disposal, inherited consumed state, same-ID recreation semantics, and expiration at consumption. | AsyncLocal scope-state lifecycle tests; no persistent replay registry. | F002C-04; `GATE_R1_023`–`026` plus expiration regression. |
| `tests/AgentEvaluationTests/Usage/ProcessingTierCompositionIntegrationTests.cs` | Tightened direct provider/stream rejection assertions; added app composition options/transport hooks, a delegating authorization recorder, failing recorder instrumentation, actual-DI bypass/endpoint/default/client-discovery tests, authorization/usage correlation, streaming lifecycle, production handler inspection, and synthetic redirect coverage. | Actual application DI, decorator instrumentation that delegates atomic behavior, synthetic terminal HTTP handlers. | F002C-01/-03/-05/-06; `GATE_COMP_001/003`, `GATE_R1_018`–`022`, `GATE_R1_028`–`037`. |

## Evidence artifacts

- `pre-remediation-named-baseline.log` — fresh 391-execution baseline captured before code/test edits.
- `post-remediation-named-test-output.log` — final full detailed named run.
- `named-regression-reconciliation.txt` — exact name comparison.
- `restore.log`, `build.log` — required full solution restore/build evidence.
- `dependency-graph-evidence.log`, `production-package-graph.log`, `test-package-graph.log` — package alignment evidence.
- `git-diff-summary.txt` — worktree and diff snapshot, including the dirty-worktree caveat.

No source/test edit created a live provider request. No commit, push, merge, or issue closure occurred.
