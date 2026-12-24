# SEC-003 — Secrets and Credential Management

## Authorized scope

Establish a minimal adapter-only repository-read credential
boundary using the accepted SEC-002 resource authorization
and SEC-TOOL-001 audit infrastructure.

Production implementation is performed manually by the
human developer. Copilot generates tests and independently
evaluates the implementation.

## Acceptance criteria

| ID | Requirement |
|---|---|
| CREDENTIAL_001 | The credential source uses one fixed environment variable name and accepts no model-supplied secret selector. |
| CREDENTIAL_002 | Missing, malformed, oversized or whitespace-containing credentials are rejected. |
| CREDENTIAL_003 | Credential access requires an explicit binding matching the approved organizational resource scope. |
| CREDENTIAL_004 | Only the approved repository-read operation, repository identifier and pinned revision are permitted. |
| CREDENTIAL_005 | Trusted employee identity, capability, active execution and running assignment remain mandatory. |
| CREDENTIAL_006 | Denied requests produce zero credential-source reads and zero trusted adapter calls. |
| CREDENTIAL_007 | An authorized synthetic request supplies the credential only to the trusted adapter interface. |
| CREDENTIAL_008 | The credential is absent from tool requests, tool results, audit records and returned exception messages. |
| CREDENTIAL_009 | Adapter results are restricted to the approved typed outcome values. |
| CREDENTIAL_010 | Credential-source failure, adapter failure and unsupported outcomes fail closed without exposing raw exception details. |
| CREDENTIAL_011 | Cancellation and invalidated authority prevent dispatch or result delivery as applicable. |
| CREDENTIAL_012 | The existing SEC-002 gateway authorization and audit enforcement remains intact. |
| CREDENTIAL_013 | Actual WebAPI composition exposes no credential source, credentialed terminal, real repository adapter or actionable repository tool. |
| CREDENTIAL_014 | Existing identity, provider, financial, lifecycle and resource authorization behavior remains intact. |
| CREDENTIAL_015 | All prior passing test identities and multiplicities are preserved, with no new build warning identities. |

## Explicit exclusions

- Production credential provisioning.
- Live repository access.
- Real Git or GitHub adapters.
- Credential rotation services.
- External secret management platforms.
- Durable credential storage.
- General-purpose credential brokers.
- Physical network or filesystem containment.
- Child-process credential isolation.
- Production deployment credentials.
- Changes to existing OpenAI or operator credential policy.

Synthetic credentials and synthetic adapters are authorized
for deterministic testing only.

Environment variables and internal .NET visibility are not
security boundaries against arbitrary trusted in-process code
or unrestricted child processes.

No production credential grant or resource activation
is authorized.

All live provider requests and external API expenditure
remain prohibited during implementation and verification.