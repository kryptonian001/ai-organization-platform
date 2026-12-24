ID	Acceptance criterion
APPROVAL_001	New requests begin pending, have server-generated unique approval/action IDs, and contain an immutable exact target binding.
APPROVAL_002	Only the actual authenticated local operator can create, approve, reject, revoke or consume approvals.
APPROVAL_003	Only the explicitly allowlisted release handoff action is supported. Production deployment and other actions remain prohibited.
APPROVAL_004	Exact organization, execution, repository, base revision, candidate revision and evidence digest are enforced. Mismatched requests do not change approval state.
APPROVAL_005	Approval requires an eligible completed delegation, trusted resource authority, completed engineering and QA assignments, matching employee identities, and a final QA assignment after the final engineering assignment. Intermediate QA assignments before final engineering are permitted.
APPROVAL_006	Pending, approved, rejected, revoked and consumed states obey the defined transition rules.
APPROVAL_007	Expired approvals cannot be approved or consumed. Approval does not extend expiration, and observed clock rollback does not restore expired authority.
APPROVAL_008	Concurrent duplicate requests and concurrent approval consumption are rejected so that an exact target cannot obtain multiple approval records or multiple successful consumptions.
APPROVAL_009	Unknown, forged, unapproved, mismatched, rejected, revoked or consumed approvals do not produce an authorized handoff record.
APPROVAL_010	Current resource, organization, lifecycle and employee authority is revalidated before approval and consumption.
APPROVAL_011	Approval state changes and authorization consumption are correlated with audit evidence. Audit failures prevent state mutation.
APPROVAL_012	Pre-cancellation prevents approval-state mutation and authorization consumption.
APPROVAL_013	The actual WebAPI composition enforces operator authentication, does not register the raw approval authority or agent approval tools, and denies approval without an approved resource scope.
APPROVAL_014	Existing lifecycle, resource authorization, financial, credential, prompt-injection and delegation restrictions remain unchanged.
APPROVAL_015	All 1,822 baseline passing test instances and their multiplicities are preserved. New tests pass, with zero failures, skips, build errors or new warning identities.

The human owner explicitly authorized the earlier SEC-004 endpoint inventory test correction in `tests/AgentEvaluationTests/Security/PromptInjectionApplicationTests.cs` to include the new approval routes.

Explicit exclusions
Include these exclusions in the acceptance document:
- Production deployment.
- Agent-controlled human approval.
- Background-worker approval initiation.
- Durable approval persistence.
- Distributed approval coordination.
- Real candidate artifact verification.
- Independent validation of the underlying QA evidence.
- Real repository operations.
- Provider activation.
- Approval-based automatic resumption of existing executions.
- New financial controls.