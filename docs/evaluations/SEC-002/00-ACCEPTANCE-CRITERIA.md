# SEC-002 — Authoritative acceptance criteria

- **Issue:** #75 — SEC-002 Resource-Level Authorization
- **Repository:** `kryptonian001/ai-organization-platform`
- **Provenance:** Original human-authorized SEC-002 implementation instructions supplied by the project owner for evaluation. This file records the authorized acceptance register and boundaries for independent evaluation; it does not expand implementation scope or authorize activation.

## RESOURCE_001–015

| ID | Authorized acceptance criterion |
|---|---|
| RESOURCE_001 | Immutable scope and canonical resource identifiers. |
| RESOURCE_002 | Pinned repository revision enforcement. |
| RESOURCE_003 | Separate engineering and QA workspaces. |
| RESOURCE_004 | Trusted work-item resource binding. |
| RESOURCE_005 | Missing or unapproved scope denied. |
| RESOURCE_006 | Employee identity and capability enforcement. |
| RESOURCE_007 | Active execution and matching running assignment required. |
| RESOURCE_008 | Exact allowlisted operation and resource. |
| RESOURCE_009 | Incorrect revision denied. |
| RESOURCE_010 | Cross-role and cross-workspace access denied. |
| RESOURCE_011 | Zero terminal calls for denied operations. |
| RESOURCE_012 | Authorization audit before dispatch. |
| RESOURCE_013 | Cancellation, audit failure and invalidated authority fail closed. |
| RESOURCE_014 | Actual application composition grants no default external resource authority. |
| RESOURCE_015 | Previously accepted behavior preserved. |

## Authorized MVP scope

SEC-002 establishes the logical resource-level authorization boundary for explicitly approved websites, repositories and employee-specific workspaces.

The policy must enforce:

- Trusted employee identity.
- Required employee capability.
- Active delegated execution.
- Matching running assignment.
- Explicit approved organizational resource scope.
- Matching admitted work-item resource scope.
- Exact typed resource operation.
- Canonical resource identifier.
- Pinned repository or workspace revision.
- Audit evidence before terminal dispatch.
- Authorization revalidation before dispatch and result delivery.

The implementation must remain fail-closed in actual production composition, with no approved default resource scope, no production resource terminal and no exposed actionable resource tool. Synthetic terminals and synthetic resource grants are authorized for deterministic testing only.

## Explicitly deferred

The following are not SEC-002 acceptance requirements:

- Actual website monitoring adapters.
- Real HTTP, Git or filesystem resource terminals.
- Physical network or filesystem isolation.
- DNS rebinding and redirect protection.
- Git credentials and credential scoping.
- Durable resource authorization state.
- Candidate revision management following remediation.
- Real resource mutation.
- Arbitrary command execution.
- Operational human-approval workflow.
- Production resource grant activation.
- Production deployment.

The provenance of future operational resource approval, physical resource containment, and stale-authority races must remain documented activation prerequisites. These limitations are not automatically SEC-002 implementation defects.
