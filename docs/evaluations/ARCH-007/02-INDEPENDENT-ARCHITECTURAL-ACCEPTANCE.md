# ARCH-007 — Independent architectural acceptance

- **Disposition:** RECOMMEND ACCEPT WITH QUALIFICATIONS; pending human owner approval
- **Review date:** 2026-12-19
- **Issue:** #26
- **Branch:** `feature/ARCH-007`
- **Starting baseline:** `bcbf1aa943527992054504c308e572c9ac369cde`
- **Proposal commit reviewed:** `6f068a13b2c5f5bb0550ddd743eb89a7ffabe74f`
- **Verification run:** [CI #80](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50517210160), exact proposal commit

This is an independent recommendation for human approval, not authorization to merge the branch, close #26, activate live providers, or change any financial/security restriction.

## Conclusion

The proposed adoption is architecturally sound within its stated boundary: reuse Microsoft Agent Framework (MAF) for agent execution and bounded sequential workflows, while keeping organizational identity, delegation rules, authorization, durable work state, financial enforcement, independent acceptance, and human release authority under application/domain control. The ADR separates demonstrated repository behavior from future design intent and unverified framework/provider properties. It does not claim that framework sessions or workflow completion establish durable jobs, security, remediation, QA, or release approval.

I recommend accepting the decision with its documented qualifications and activation gates. The README accurately describes the accepted process-local synthetic financial MVP and scopes the organizational roadmap as planned rather than implemented.

## Scope and change-boundary verification

At the proposal commit compared with the authorized starting baseline, the only changed paths are:

1. `docs/evaluations/ARCH-007/01-MAF-ARCHITECTURE-DECISION.md`
2. `README.md`

The diff is documentation-only. No production source, tests, dependency manifests, configuration, or CI workflow changed. The required acceptance record in this file is the only additional file created by this review. No tests were added and no provider calls were made.

## Capability classification review

| Classification | Independent finding and repository evidence |
|---|---|
| **Native and demonstrated** | The WebAPI composes keyed `ChatClientAgent` instances through `AddAIAgent` (`src/Agents.WebAPI/Agents/ExecutiveAgentExtensions.cs`, `IncidentWorkflowAgents.cs`). The application invokes typed `RunAsync<DelegationPlan>` and creates a framework session for each assignment (`src/Organization.Application/Services/DelegationService.cs`). The incident workflow uses `AgentWorkflowBuilder.BuildSequential` (`src/Agents.WebAPI/Workflows/IncidentInvestigationWorkflow.cs`). Tests use real MAF agent/workflow components with synthetic or mock clients; execution/order, session invocation isolation, and actual-host workflow assertions are present in `tests/AgentEvaluationTests/Delegation/DelegationExecutionTests.cs`, `DelegationIsolationTests.cs`, and `Usage/WorkflowHttpIntegrationTests.cs`. These tests establish composition and deterministic synthetic behavior, not live model quality or production outcomes. |
| **Extensible framework mechanisms** | `IChatClient` registration and usage tracking provide the provider/telemetry seam. CTO function tools use `AIFunctionFactory.Create`; the accepted actual-host synthetic financial integration evidence includes a MAF tool-loop test observing distinct underlying calls and reservations (`tests/AgentEvaluationTests/Financial/ActualFinancialApplicationTests.cs`, `COST_106_MafToolLoopRecordsOneUnknownFinancialResultPerProviderCall`). These mechanisms do not themselves authorize resources or establish broad tool safety. |
| **Custom organizational responsibilities** | `DelegationService` imposes allowed roles, assignment count, sequence and required acceptance criteria; its tests assert invalid plans are rejected before employee invocation. Trusted employee identity, policy decisions, permissions, durable employee/work state, retries/recovery semantics, independent QA, audit and human release approval remain application/domain responsibilities, not capabilities shown to be supplied by MAF. |
| **Financial/security enforcement boundaries** | Financial admission and settlement are enforced by application-owned reservation and transport components, not by MAF. Existing accepted evidence describes the boundary as synthetic and process-local, with reservations before dispatch, atomic limits, correlated evidence, unresolved exposure on incomplete evidence, and no production financial authority. Provider-specific request restrictions do not amount to generalized employee/tool/resource authorization. The ADR correctly makes deterministic authorization at actual action boundaries and human approval prerequisites for actionable tools; prompts, plans and workflow completion are not security controls. |
| **Unsupported or unverified** | Durable MAF session serialization/restoration, restart recovery, concurrent durable state, exactly-once delivery, general employee authorization, real remediation and test execution, and production release authority are not established by this evidence. Live-provider behavior, provider suitability/eligibility and blocked live delegation scenarios remain unverified. The ADR identifies these limits and avoids inferring them from package declarations or synthetic tests. |

Dependency declarations at the reviewed baseline support the ADR's version statement: `net10.0`; MAF core/workflows `1.28.0`; hosting/DevUI `1.13.0-preview.260703.1`; abstractions `11.0.1`; OpenAI adapter packages `Microsoft.Extensions.AI.OpenAI 10.11.0` and `OpenAI 2.14.0`; and test packages including xUnit v3 `4.0.4`. These are manifest declarations, not independently resolved-transitive-version or compatibility claims. No package was changed or restored for this review.

The alternatives section is appropriately limited to project trade-offs: retain working MAF/application orchestration; do not replace it with a custom `IChatClient` execution layer or a second framework without a concrete gap; reject MAF/prompts as the organization or security authority. It does not present an unsupported general feature comparison.

## Financial restrictions and README

The README's financial summary matches the accepted [FIN-BUDGET-001F final acceptance](../FIN-BUDGET-001/F/01-FINAL-INDEPENDENT-FINANCIAL-MVP-ACCEPTANCE.md): conservative synthetic process-local request bounds; mandatory pre-dispatch reservation; atomic organization/employee limits; correlated, evidence-qualified settlement; unresolved exposure for unknown/incomplete evidence; and explicit non-production, non-durable, non-distributed limitations. It does not turn pricing approval into provider-execution authority.

The $0.00 authorized external API expenditure, no-live-request restriction, GPT-6 Luna / Standard restriction, production prohibition, and qualifications remain explicit. The initial organizational roadmap consistently marks the persistent employee foundation, secure runtime/action authorization, local operational vertical slice, isolated remediation, independent QA, and human release approval as future work; messaging, portal and broader expansion remain deferred. No financial work is reopened or authorized by this decision.

## CI and regression verification

- [CI #77](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50510547848) is the accepted baseline run on `bcbf1aa`. The accepted financial record documents **1,306 passed identities, zero failed/skipped tests, zero build errors, and 34 existing warnings**.
- [CI #80](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50517210160) is a completed successful push run on the exact proposal commit. GitHub run/job metadata reports the `verify` job and each workflow step successful, including baseline selection, complete-solution restore/build, comparator tests, baseline/current test discovery, both network-isolated test executions, regression comparison and evidence publication.
- The unchanged workflow uses the existing deterministic seed (`12345`) and `isolated-dotnet.sh` for discovery and both test executions. That script creates a fresh network namespace, enables loopback only, and fails if any route exists. Restore and build precede the isolated execution and require network access; they are not described as network-isolated. No provider credentials are supplied by the workflow.
- The comparator requires each previously passing test identity (including multiplicity) to remain `passed`; the successful comparison therefore establishes preservation of the accepted 1,306 passing identities. The authorized diff changes no tests and adds none, so there is no newly introduced test inventory to account for. Successful test steps and comparator establish zero failures and no skipped/lost baseline identities; successful build steps establish zero build errors.
- The CI #80 artifact and raw logs were not readable through the available read-only GitHub API context (artifact download returned 401; log download returned 403). Accordingly, this record relies on the run/job-step conclusions and the checked-in workflow/comparator semantics for the current regression result; it does not claim to have independently parsed CI #80's raw CTRF/TRX totals or warning count. The accepted #77 figures above come from the existing accepted evaluation evidence.

No local unisolated test run was substituted for CI, and no live provider request or external API expenditure was made.

## Recommendation and limitations

**Recommend ACCEPT WITH QUALIFICATIONS** for the architectural decision as written. Acceptance is limited to the decision to reuse MAF for current agent execution and bounded workflow composition, with future work gated by the ADR's explicit security, persistence, financial, provider, QA and human-approval requirements. This review does not certify external MAF capabilities beyond repository evidence, live-provider behavior, production readiness, or financial durability.

Human owner approval remains required. Stop here: do not merge `feature/ARCH-007` or close #26 as part of this acceptance evaluation.
