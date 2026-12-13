# FIN-BOUND-002C-R2 Independent Closure Evaluation

## Determination

**Passed.** F002C-02-R1 is closed within the approved deterministic scope. FIN-BOUND-002C is eligible for formal closure within that same scope; the human owner retains responsibility for closing the issues. Neither GitHub issue was changed.

The R2 tool-choice policy, authorization ordering, payload-preservation behavior, and application composition passed the independent source review and deterministic verification described below. No in-scope blocking implementation deficiency was identified.

## Method and evidence

The evaluation was read-only with respect to source, tests, configuration and dependencies. The reviewed implementation and integration surfaces were:

- `src/AI.OpenAI/Transport/OpenAIRequestValidator.cs`
- `src/AI.OpenAI/Transport/OpenAIRequestGateHandler.cs`
- `tests/AgentEvaluationTests/Security/OpenAIRequestGateRemediationTests.cs`
- `tests/AgentEvaluationTests/Usage/ProcessingTierCompositionIntegrationTests.cs`
- Related provider registration, usage tracking, authorization context, synthetic terminal-handler, and regression-test infrastructure.

The validator validates messages and function declarations before `ValidateToolChoice`; the handler performs that full validation before calling `TryConsume`, then calls the terminal handler only after successful consumption. The relevant ordering is visible in the validator around lines 169–175 and 319–390, and gate handler around lines 107–124.

The installed `Microsoft.Extensions.AI.Abstractions` 11.0.1 API was checked from its net10.0 XML metadata. `ChatOptions.ToolMode` documents null as equivalent to `ChatToolMode.Auto`; the API documents Auto, None, RequireAny, and `RequireSpecific(string)`. The real application-composition tests use these installed types and route requests to a synthetic terminal handler. The Auto test permits omission of `tool_choice` (which the installed API defines as the same mode as Auto); if present, it requires the serialized value `"auto"`. The named-choice rejection integration test finds the specific `ProviderRequestRejectedException` and reason, so it is gate-policy rejection—not an unrelated SDK exception.

## Restore, build, and tests

- Restore: `dotnet restore src/AIOrganizationPlatform.slnx` — succeeded; all projects were up to date.
- Build: `dotnet build src/AIOrganizationPlatform.slnx --no-restore` — succeeded, **0 warnings, 0 errors**.
- Complete deterministic suite: `dotnet test tests/AgentEvaluationTests/AgentEvaluationTests.csproj --no-build --no-restore --output Detailed --show-test-results all` — **479 passed, 0 failed, 0 skipped** using the Microsoft.Testing.Platform-compatible runner.
- Discovery: `dotnet test ... --list-tests` — **471 discovered entries**.

The previous independently verified baseline was 434 executions and 426 discovery entries. Exact named comparison found **434/434 retained**, **0 missing**, **0 renamed**, and **45 added**. Current actual test names and parameterized execution counts are in `named-regression-reconciliation.txt` and `executed-tests.log`.

The 8-entry discovery/execution difference is unchanged from baseline. `--list-tests` lists `DelegationValidationTests.ExecuteAsync_InvalidPlan_RejectsBeforeEmployees` once, whereas execution expands its nine InlineData cases (DEL-VAL-001 through DEL-VAL-009). Thus 471 discovery entries correspond to 479 execution results without skips or failures. The 354-execution historical run was not independently reproduced; this evaluation preserves that limitation.

### R2 execution reconciliation

| Test method | Executions |
|---|---:|
| GATE_R2_001 — Supported choices | 8 |
| GATE_R2_002 — Invalid choices | 24 |
| GATE_R2_003 — Missing declarations | 4 |
| GATE_R2_004 — Invalid declarations | 5 |
| GATE_R2_005 — Authorization lifecycle | 1 |
| GATE_R2_006 — Serialization failure | 1 |
| GATE_R2_007 — Application acceptance | 1 |
| GATE_R2_008 — Application rejection | 1 |
| **R2 additions** | **45** |
| Existing baseline | 434 |
| **Current executions** | **479** |

## R2 policy assessment

The source and tests establish the requested rules:

1. Omitted choice, `none`, and `auto` are accepted.
2. `required` requires at least one validated function declaration.
3. Named choices must equal a declared name; declarations use an ordinal, case-sensitive set.
4. Unsupported/hosted discriminators, unknown strings, JSON null, booleans, numbers, arrays, malformed/missing function objects, and missing/blank/non-string names reject with controlled reasons.
5. Unknown choice properties and unknown properties within the selected choice's nested function object reject. Recursive duplicate-property detection rejects duplicate JSON properties; duplicate declared function names reject.
6. Gate-level tests assert the `ProviderRequestRejectedException` reason, zero terminal sends, and unconsumed authorization. A rejected request followed by a valid `auto` request in the same scope sends once and consumes authorization once.
7. Accepted direct-gate payload bytes equal the bytes observed at the terminal handler. An unrelated serialization exception is asserted to be the original exception instance and does not send or consume authorization.
8. The actual application composition accepts Auto and rejects an undeclared named choice at the gate. The rejection records failed usage with matching request, execution and assignment IDs, unknown token counts left null, and no authorization remaining after request-scope disposal.

The complete existing suite also passed, covering the prior F002C-01 through F002C-07 dispositions and the specified mandatory transport, authorization lifecycle/concurrency, snapshot identity, output-token limit, retry, usage correlation, streaming, function-call, structured-output, workflow, cancellation and exception-preservation regressions. See the transport assessment for evidence boundaries.

## Dependency verification

Resolved production and test graphs align with the requested versions:

- Target framework/runtime: .NET 10 (`net10.0`; runtime 10.0.16 installed). The repository selects SDK 11.0.100 through `global.json`.
- Microsoft Agent Framework: 1.28.0.
- OpenAI: 2.14.0.
- Microsoft.Extensions.AI.OpenAI: 10.11.0.
- Microsoft.Extensions.AI.Abstractions: 11.0.1.
- System.ClientModel: 1.15.0 in both production and test graphs.

No unexpected resolved version or dependency change was found. Full command output is in `dependency-graph-evidence.log`.

## Boundaries and limitations

This is deterministic implementation-level closure evidence, not a provider or financial-control certification. There were **0 live provider requests, 0 provider-request attempts, and $0.00 API expenditure**. All provider-response tests use synthetic handlers; no live provider call was made.

No verification is claimed for live provider compatibility, verified input-token bounds, complete provider billing coverage, monetary budget reservations, persistent financial controls, durable replay prevention, process-wide network or credential isolation, authenticated authorization issuance, employee-level function-tool authorization, or execution-wide model request limits. The 4 MiB cap is a byte-size limit, not a verified token limit. The documented terminal-handler disposal ownership limitation remains unchanged; no independent evidence of a new defect was established.

The worktree was dirty before evaluation. That state is recorded in `initial-state.log`; it was preserved. Evaluation artifacts were written only under `docs/evaluations/fin-bound-002c-r2/`. No source, test, configuration, dependency, `.gitignore`, or issue files were changed by this evaluation; no stage, commit, push, merge, or issue closure was performed.

## Artifact index

See `evaluation-results.json` for machine-readable results; `identified-deficiencies.md` for the scoped deficiency disposition; `transport-security-assessment.md` for the transport review; `named-regression-reconciliation.txt` for exact name/count comparison; and `fin-bound-002c-r2-evaluation-brief.md` for a self-contained architectural-review brief.