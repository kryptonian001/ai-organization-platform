# FIN-BOUND-002C-R2 — Independent Closure Evaluation Brief

## Purpose and decision request

This brief is self-contained context for architectural review of the deterministic FIN-BOUND-002C remediation, specifically F002C-02-R1 and the R2 function-tool-choice validation. The evaluator's determination is **Passed**: F002C-02-R1 is closed within the approved deterministic scope, and FIN-BOUND-002C is eligible for formal closure within that scope. Formal issue closure remains the human owner's responsibility; no issue was changed.

## Implementation under evaluation

The OpenAI transport gate receives each configured application request. `OpenAIRequestValidator.ValidatePayload` verifies payload structure and function declarations before applying `ValidateToolChoice`. The gate completes envelope/payload validation and cancellation checks before atomically consuming the request authorization; it calls the terminal handler only after successful consumption. Rejected requests raise controlled `ProviderRequestRejectedException` reasons before terminal send.

Supported choice policy: omitted choice, `none`, and `auto` are allowed; `required` requires at least one valid declared function; a named function must match a declared function name exactly. Only function choices are supported. Unknown choice values/types, invalid or missing function objects/names, unknown choice fields, duplicate JSON properties, and duplicate function declaration names reject. The implementation uses ordinal, case-sensitive declaration matching.

Tests exercise both direct gate behavior and actual application composition. Direct gate rejection tests assert the policy exception and reason, zero terminal sends, and unchanged authorization. A valid request after a policy rejection consumes the same authorization once. Accepted payload bytes are compared to transmitted bytes. An unrelated serialization failure preserves the original exception instance. Application rejection verifies the gate-specific exception inside the SDK error chain, failed usage status, matching request/execution/assignment IDs, null unknown token counts, and authorization unavailability after scope disposal.

The installed package is Microsoft.Extensions.AI.Abstractions 11.0.1. Its net10.0 XML states that null ToolMode is treated like Auto and documents `ChatToolMode.Auto`, `None`, `RequireAny` and `RequireSpecific(string)`. Application tests exercise Auto and RequireSpecific through real composition with synthetic terminal responses. The Auto test accepts omitted tool_choice (API-equivalent default) and, if present, requires `auto`.

## Verification

- Restore: `dotnet restore src/AIOrganizationPlatform.slnx` succeeded; projects were up to date.
- Build: `dotnet build src/AIOrganizationPlatform.slnx --no-restore` succeeded with 0 warnings and 0 errors.
- Full deterministic AgentEvaluationTests suite with the Microsoft.Testing.Platform-compatible runner: 479 passed, 0 failed, 0 skipped.
- Current discovery list: 471 entries.
- Baseline: 434 executions and 426 discovery entries; all 434 prior names retained, 0 missing, 0 renamed, 45 added.
- Actual additions: R2_001 8, R2_002 24, R2_003 4, R2_004 5, R2_005 1, R2_006 1, R2_007 1, R2_008 1 = 45; total 479.

Discovery and execution differ by 8 because a pre-existing nine-case InlineData theory is listed as one generic method but expands into nine test-result names. The same +8 relationship was already in the R1 baseline. All expanded cases passed. The historical 354-execution run was not independently reproduced.

Resolved versions: net10.0/.NET runtime 10.0.16; Microsoft Agent Framework 1.28.0; OpenAI 2.14.0; Microsoft.Extensions.AI.OpenAI 10.11.0; Microsoft.Extensions.AI.Abstractions 11.0.1; System.ClientModel 1.15.0 in both production and test graphs. The configured SDK is 11.0.100. No unexpected dependency changes were found.

## Original disposition status

The prior independent R1 assessment recorded F002C-01 remediated; F002C-02 remediated; F002C-03 remediated within configured application path; F002C-04 remediated for approved scope-level semantics; F002C-05 remediated; F002C-06 remediated with bounded redirect evidence; F002C-07 reconciled with historical-artifact limitation. The 479-test regression run passed existing tests for mandatory transport, authorization concurrency/lifecycle, snapshot identity, output limit, SDK retry restrictions, usage correlation, streaming, function calling, structured output, sequential workflows, cancellation and exception preservation. R2 introduces no detected regression in these tested areas.

## Assurance limits

No provider request or attempt occurred; API expenditure was $0.00. Provider tests use synthetic terminal handlers. This evaluation does not verify live provider compatibility, input-token bounds, complete provider billing, monetary reservations, persistent financial controls, durable replay prevention, process-wide network/credential isolation, authenticated authorization issuance, employee-level function-tool authorization, or execution-wide model request limits. The 4 MiB cap is a byte limit, not a token limit. The documented terminal-handler disposal ownership limitation remains unchanged. The original 354-execution run was not independently reproduced.

## Worktree and review question

The worktree was dirty before evaluation and was preserved. Evaluation artifacts were written only in `docs/evaluations/fin-bound-002c-r2/`; no source, test, configuration, dependency or ignore file was changed by the evaluator. No commit, staging, push, merge, or issue action was performed.

**Architectural review question:** Are the deterministic transport-gate and in-process authorization guarantees appropriately bounded and worded for formal closure, given the explicit non-claims above and the preserved terminal-handler disposal ownership limitation?