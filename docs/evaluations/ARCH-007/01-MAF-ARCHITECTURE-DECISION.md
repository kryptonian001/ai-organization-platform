# ARCH-007 — Adopt Microsoft Agent Framework for agent execution

**Status:** Proposed architecture decision; pending independent review and owner acceptance  
**Date:** 2026-12-19  
**Tracking issue:** [#26](https://github.com/kryptonian001/ai-organization-platform/issues/26)  
**Inspected baseline:** [`bcbf1aa943527992054504c308e572c9ac369cde`](https://github.com/kryptonian001/ai-organization-platform/commit/bcbf1aa943527992054504c308e572c9ac369cde) (main after PR #125)  
**Accepted regression baseline:** [CI #77](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50510547848), 1,306 passing identities, zero failed/skipped, zero build errors, 34 existing warnings.

## Context and decision

Adopt the existing Microsoft Agent Framework (MAF) as the **agent execution and bounded workflow framework**, not as the organization's employee system, policy authority, persistence layer, or security boundary. Continue using the real MAF agents with the Microsoft.Extensions.AI `IChatClient` abstraction and the existing application-owned delegation service. Do not replace working orchestration, add a second framework, migrate providers, upgrade packages, or build new infrastructure in this ADR.

The first organizational MVP is one website, one repository, four stable employees (CTO, SRE, SoftwareEngineer, QAEngineer), one concurrent incident, controlled investigation and isolated remediation, independent QA evidence, and human release approval. Current agents give advisory findings; they do not yet perform that complete workflow.

## Repository version evidence

The checked-in manifests target `net10.0`; `global.json` requests SDK 11.0.100 with latestPatch roll-forward and Microsoft.Testing.Platform. The WebAPI and Application manifests pin Microsoft.Agents.AI and Microsoft.Agents.AI.Workflows 1.28.0; WebAPI pins Hosting and DevUI 1.13.0-preview.260703.1; Abstractions 11.0.1; AI.OpenAI pins Microsoft.Extensions.AI.OpenAI 10.11.0 and OpenAI 2.14.0. Tests pin xUnit v3 4.0.4 and Moq 4.21.0. These are checked-in declarations, not a new independent restore or proof of every resolved transitive version. Do not infer support from a newer framework release.

## Capability and ownership matrix

| Capability | Classification / evidence | MVP design |
|---|---|---|
| Agent execution and keyed hosting | **Native, demonstrated in repository**: `ChatClientAgent`, `AddAIAgent` and real agents over mock/synthetic clients. | Reuse four keyed agents; application binds trusted employee ID independently of the agent role string. |
| Structured responses | **Native, synthetic evidence**: `RunAsync<DelegationPlan>`; execution and validation tests use real agent and mock client. | Validate every returned plan deterministically; schema success is not authorization. |
| Tool/function calling | **Native execution mechanism, extensible**: CTO registers `AIFunctionFactory.Create` tools; actual WebAPI synthetic tool-loop financial tests observe two underlying calls. | Authorize tools/resources/arguments at actual action boundaries; static information tools do not demonstrate general tool authority. |
| Sessions | **Native creation demonstrated**: `CreateSessionAsync` per assignment and separate execution/assignment IDs; isolation tests check independent invocation messages. Prior session retention/restoration exercises are not independently reproduced in this ADR. | Use framework sessions for conversation context; stable employee ID, durable work history, authorization and recovery are custom. Durable session serialization, restoration after restart and concurrent state are not accepted by this ADR. |
| Sequential workflow | **Native, demonstrated with synthetic/mock clients**: `AgentWorkflowBuilder.BuildSequential` routes SRE → engineer → QA → CTO; actual-host workflow tests exercise framework composition. | Reuse native sequencing for bounded flows where appropriate. Workflow completion does not imply a real remediation/test/release. |
| Delegation | **Custom application orchestration**: `DelegationService` calls CTO structured plan, validates allowed roles/count/sequence/required fields, creates assignment context, passes earlier results and obtains executive assessment; existing tests cover execution order, validation, cancellation, failures and isolation. | Extend the existing path for persistent assignments, enforceable employee authority, bounded delegation and escalation. Do not claim MAF supplies the organization's reporting or permission model. |
| Provider integration and telemetry | **Extensible**: `IChatClient` keyed registration, OpenAI adapter, `UsageTrackingChatClient` and request correlation; final E/F actual-host synthetic evidence. | Preserve the provider boundary and per-underlying-call instrumentation; no raw client bypass. Local Ollama/Copilot projects are placeholders; suitability/eligibility unverified. |
| Financial governance | **Custom, accepted synthetic process-local boundary**: trusted bounds, reservation-before-dispatch, atomic organization/employee exposure, identity correlation, settlement with qualifications, fail-closed restrictions. | Preserve all BUD-ADR-001–019 and F limitations. No financial redesign, no unknown-to-zero conversion, no live provider authority, no unattended billable execution. |
| Security and approvals | **Custom requirements / not generally implemented**: current gate enforces provider-specific policy; no demonstrated general employee tool/resource authorization boundary. | Design minimal contracts in SEC-GOV-001; implement minimum #24 and #75–#81 protections before actionable tools. Prompts, framework execution and model-proposed plans are not security boundaries. |
| Persistent employee/work state, monitoring, real implementation and independent QA | **Custom, not established**: domain/worker and role projects remain largely placeholders; advisory assignments do not modify source or execute real tests. | Build M1–M3 vertical slice; persist employee identity, incident/assignments and evidence, isolate approved code changes, verify exact revision with independent QA, and require human approval for release. |

## Architecture boundaries

- **Organization.Domain:** owns business invariants, employee identity/role/permissions/reporting, and work lifecycle rules; no dependency on MAF or provider SDKs.
- **Organization.Contracts:** provider-independent DTOs and correlation contracts.
- **Organization.Application:** use cases, existing delegation and policy/service ports; framework-coupled orchestration stays an acknowledged current dependency, not a mandate to refactor it now.
- **Organization.Infrastructure:** persistence adapters for employee and work state; separately authorized financial persistence remains deferred.
- **Agents.Runtime:** execution context, framework integration and middleware, including tracked chat clients; extend only as necessary to implement trusted execution.
- **AI.OpenAI / future provider projects:** provider-specific adapters and gated transport; provider selection is separate from MAF adoption.
- **Agents.WebAPI:** current composition root and prototype; avoid creating a competing API/worker architecture for the first slice.
- **Human CEO:** sole final authority for budget/permission changes and production approval. CTO proposes; deterministic enforcement validates. No unrestricted host, production credentials, or Docker socket access.

Maintain one path for each employee action: trusted employee and assignment context → deterministic policy decision → scoped tool or provider adapter → actual evidence and correlated audit → independent acceptance. Preserve separate roles for implementation and QA. Persist the minimum organizational state without requiring financial SQL persistence for synthetic/local evaluation. Start with sequential execution, one monitored website, and a bounded local workspace; no distributed message broker, dynamic workforce, or portal prerequisite.

## Alternatives considered

| Alternative | Decision and reason |
|---|---|
| Retain MAF and custom organization services | **Selected.** Current compiled manifests, composed agents, delegation and synthetic tests support reuse. Limit framework dependence to what execution needs. |
| Build agent execution directly on `IChatClient` without MAF | **Not selected now.** Would require replacing working agent/session/workflow integration and revalidating behavior without a demonstrated MVP benefit. Keep provider interface as a seam. |
| Replace with another orchestration framework or add a second orchestration stack | **Deferred.** No verified comparative evidence or material blocker justifies migration. Reassess only for a concrete capability gap. |
| Make MAF or prompts the entire organization/governance system | **Rejected.** Existing evidence does not establish authoritative employee identity, durable work acceptance or security authorization. Such invariants remain deterministic application responsibilities. |

These are project-specific trade-offs, not an external feature comparison or proof that alternatives cannot meet the requirements.

## Limitations and activation gates

- No live model calls were performed by this ADR. Actual real-provider behavior, tool quality, and ten blocked live delegation scenarios (#23) remain unverified.
- Accepted financial protection is process-local and synthetic: not restart-safe, distributed, multi-instance or production-ready; incomplete billing retains unresolved exposure. No explicitly approved real budget or real-provider input/billing authority is established. OpenAI model/tier restrictions remain GPT-6 Luna/Standard and external provider expenditure remains authorized at $0.00.
- Local provider feasibility (#88) is a separate conditional task. No new provider integration or activation is authorized.
- MAF session state is not an employee database, reliable job queue, or audit trail. Do not infer exactly-once delivery, durable recovery, or independent QA from framework functionality.
- DevUI/disabled Responses and Conversations are not treated as a supported alternative untracked execution surface.
- No production action or unattended live inference follows from this ADR. Preserve existing restrictions and network-isolated CI.

## Evidence and independent acceptance

Source links at the inspected revision:

- [WebAPI manifest](https://github.com/kryptonian001/ai-organization-platform/blob/bcbf1aa943527992054504c308e572c9ac369cde/src/Agents.WebAPI/Agents.WebAPI.csproj), [Application manifest](https://github.com/kryptonian001/ai-organization-platform/blob/bcbf1aa943527992054504c308e572c9ac369cde/src/Organization.Application/Organization.Application.csproj), [OpenAI manifest](https://github.com/kryptonian001/ai-organization-platform/blob/bcbf1aa943527992054504c308e572c9ac369cde/src/AI.OpenAI/AI.OpenAI.csproj), [test manifest](https://github.com/kryptonian001/ai-organization-platform/blob/bcbf1aa943527992054504c308e572c9ac369cde/tests/AgentEvaluationTests/AgentEvaluationTests.csproj), [global.json](https://github.com/kryptonian001/ai-organization-platform/blob/bcbf1aa943527992054504c308e572c9ac369cde/global.json).
- [Executive agent registration](https://github.com/kryptonian001/ai-organization-platform/blob/bcbf1aa943527992054504c308e572c9ac369cde/src/Agents.WebAPI/Agents/ExecutiveAgentExtensions.cs), [incident workflow](https://github.com/kryptonian001/ai-organization-platform/blob/bcbf1aa943527992054504c308e572c9ac369cde/src/Agents.WebAPI/Workflows/IncidentInvestigationWorkflow.cs), [delegation service](https://github.com/kryptonian001/ai-organization-platform/blob/bcbf1aa943527992054504c308e572c9ac369cde/src/Organization.Application/Services/DelegationService.cs).
- [Real-MAF test fixture](https://github.com/kryptonian001/ai-organization-platform/blob/bcbf1aa943527992054504c308e572c9ac369cde/tests/AgentEvaluationTests/Infrastructure/AgentTestFixture.cs), [delegation execution](https://github.com/kryptonian001/ai-organization-platform/blob/bcbf1aa943527992054504c308e572c9ac369cde/tests/AgentEvaluationTests/Delegation/DelegationExecutionTests.cs), [isolation](https://github.com/kryptonian001/ai-organization-platform/blob/bcbf1aa943527992054504c308e572c9ac369cde/tests/AgentEvaluationTests/Delegation/DelegationIsolationTests.cs), [workflow HTTP integration](https://github.com/kryptonian001/ai-organization-platform/blob/bcbf1aa943527992054504c308e572c9ac369cde/tests/AgentEvaluationTests/Usage/WorkflowHttpIntegrationTests.cs).
- [Financial MVP final acceptance](../FIN-BUDGET-001/F/01-FINAL-INDEPENDENT-FINANCIAL-MVP-ACCEPTANCE.md), [E integration evidence](../FIN-BUDGET-001/E/01-INTEGRATION-EVALUATION.md), [main CI #77](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50510547848).

An independent reviewer must check that capability classifications match source/test evidence, scope and README correction are documentation-only, all restrictions/qualifications remain, and unchanged deterministic CI preserves the 1,306 baseline identities (or the actual verified later baseline). No new tests are required by this documentation-only task unless owner approves correction of a demonstrated material deficiency. Record review and CI outcome before closure. Do not mark this decision independently accepted or merge before authorization.

**Next eligible task after acceptance:** #25 SEC-GOV-001 — minimal governance architecture design, not implementation of a generalized policy platform.
