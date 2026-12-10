# Identified Deficiencies — Usage Tracking Hardening

Findings are from current-source inspection and the deterministic test run. No application or test source was changed. Severity reflects usage-tracking completeness and confidence, not financial exposure.

## Medium — Incident workflow HTTP endpoint lacks correlation scope

`src/Agents.WebAPI/Program.cs:150-162` invokes the `incident-investigation-agent` without beginning an `IUsageExecutionContext` scope. The actual workflow agent calls are routed through tracked clients, but this endpoint's records have null execution/assignment IDs. `WorkflowUsageTests.USGH_007_WorkflowUsageIsCorrelated` passes only after the test itself calls `BeginScope`; it does not exercise this HTTP handler. Delegation execution does establish a scope (`DelegationService.cs:48-52`) and nests assignment scopes.

## Medium — DevUI behavior and tracking path are unverified

`Program.cs:76-80,341-343` enables/maps DevUI in Development. `src/Agents.WebAPI/README.md:60` describes DevUI as an OpenAI-compatible client using Responses and Conversations, while the corresponding service registrations and endpoint mappings are commented out at `Program.cs:72-74,95-97`. Source inspection finds no active direct Responses/Conversations registration, but does not prove whether DevUI invokes registered agents in-process, fails without those endpoints, or has another provider path. No live host or DevUI request was started, as required. This is an unresolved hosting-surface verification item, not a confirmed raw-client bypass.

## Medium — Recorder is volatile and process-local

`InMemoryUsageRecorder` stores data in a `ConcurrentQueue` and is registered as a singleton. Records are thread-safe within one process but are not durable across restart and are not aggregated across instances. The evaluation does not establish retention, access control, invoice reconciliation, or provider-side completeness. This is a storage/accounting limitation, not a discovered chat-client bypass.

## Low — Test inventory differs from the stated expectation

The expected inventory was 21 hardening + 41 existing = 62. Execution ran 72 cases: 31 hardening + 41 existing. The MTP test listing reported 64 entries because the nine-case `DEL-VAL-001..009` MemberData theory appears as one listing entry and expands at execution. All 72 executed cases passed; the discrepancy is inventory/reporting, not a failing assertion. The hardening case expansion should be reconciled with the expected inventory before treating 62 as the canonical count.

## Low — Provider-specific streaming semantics remain unverified

The wrapper defaults to `SingleReportOnly`, marks multiple usage reports ambiguous, logs a warning, and leaves counts unknown; selectable Incremental and Cumulative policies have synthetic tests. These tests establish the accumulator's behavior for the supplied frames only. They do not prove that OpenAI or another provider emits incremental, cumulative, or single final usage reports in actual streaming. The default's conservative unknown handling avoids claiming a provider-specific aggregation guarantee.

## Low — An extra keyed role has no matching agent factory

`Program.cs:29-36,38-62` registers `writer` as a tracked keyed chat client, but no `writer` agent factory is registered in the inspected application source. This does not bypass tracking; it is an unused registration and should not be counted as actual agent coverage.

## No confirmed raw chat-client bypass in inspected application source

All active production `IChatClient` construction is in the keyed registration loop in `Program.cs:38-62`, where each provider client is immediately wrapped. CTO and all three incident workers resolve keyed clients (`ExecutiveAgentExtensions.cs:13-15`; `IncidentWorkflowAgents.cs:11-42`). No active unkeyed `IChatClient` registration or direct provider invocation outside the decorator was found. Responses/Conversations registration and mapping are disabled. The DevUI caveat above remains unverified rather than a confirmed bypass.

## Accounting and expenditure boundary

The tests use mocks and synthetic usage. They do not establish provider billing accuracy, actual token counts, invoice reconciliation, pricing, spend ceilings, or API budget enforcement. No such pricing, financial-accounting, or budget-enforcement behavior was implemented or evaluated; external provider expenditure was $0.00.