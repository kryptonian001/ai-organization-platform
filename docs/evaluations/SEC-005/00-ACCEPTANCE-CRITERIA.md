# SEC-005 — Delegation and Recursion Protection

## Authorized scope

Reuse the accepted RUN-003, RUN-006, EMP-004 and SEC-001 implementations.

Add production delegation admission enforcement and explicit rejection of null assignment elements. Preserve the existing delegation architecture.

## Acceptance criteria

| ID | Requirement |
|---|---|
| DELEGATION_SEC_001 | Production delegation requires actual local operator authentication and a matching trusted initiating origin. |
| DELEGATION_SEC_002 | Missing, fabricated, unauthorized or mismatched origins are rejected before lifecycle admission, usage recording or provider dispatch. |
| DELEGATION_SEC_003 | Nested delegation is rejected during CTO planning, employee assignment execution, CTO final assessment and existing incident execution. Supplying a fabricated or alternate origin cannot bypass recursion protection. |
| DELEGATION_SEC_004 | Self-delegation, unauthorized recipients, inactive employees and invalid reporting relationships remain prohibited. |
| DELEGATION_SEC_005 | Assignment counts, identities, sequences and recorded assignment state remain bounded and enforced. |
| DELEGATION_SEC_006 | Null assignment elements are explicitly rejected before plan recording or employee assignment dispatch. |
| DELEGATION_SEC_007 | Failed assignments and controlled escalation cannot create unauthorized recursive executions. |
| DELEGATION_SEC_008 | Actual WebAPI composition exposes the authenticated delegation service, not an independently registered undecorated service. Valid authenticated delegation remains functional. |
| DELEGATION_SEC_009 | All 1,804 previously passing test instances and multiplicities are preserved. New focused tests pass with zero failures, skips, build errors or new warning identities. |

## Security restrictions

- Preserve native MAF orchestration.
- Do not introduce additional employee roles.
- Do not expose delegation as an actionable employee tool.
- Do not modify financial policies or provider configurations.
- No live provider requests or external API expenditure.

## Qualifications

The production admission decorator protects the supported application entry point. It is not a security boundary against arbitrary trusted in-process code.

Direct application-service invocation remains available to isolated synthetic unit test fixtures.

The MVP accepts only the existing authenticated local HTTP initiation mechanism. Future non-HTTP background initiation requires an explicitly authorized and independently verified admission mechanism.

Existing process-local lifecycle state is not restart-safe or distributed.

Broader provider governance integration remains RUN-010. Human approval enforcement remains SEC-006.