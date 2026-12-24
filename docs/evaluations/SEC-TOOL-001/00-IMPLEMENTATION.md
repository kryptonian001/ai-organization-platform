# SEC-TOOL-001: CTO tool authorization

The two organization-information tools registered on the CTO agent are wrapped by a server-side authorization check. The wrapper captures the registered employee and execution context, checks the active employee capability, trusted local-operator origin, running lifecycle and allowed CTO phase, and validates the tool and resource arguments before invoking the existing read implementation. The employee role argument must be one of the four exact registered agent keys; extra arguments and other roles are rejected. The model's prompt or supplied arguments do not select the trusted identity.

Each invocation records an in-memory denial or an authorization followed by completion, failure, or cancellation. The authorization record must be appended before the read proceeds. Audit entries contain identifiers and reason codes, not prompt or argument contents. If audit append fails, the invocation fails.

## Boundaries and limitations

- This is a gate for the two currently registered CTO read tools, not a general interceptor for arbitrary future functions or direct calls to the underlying static methods. New tools and other invocation paths must be explicitly governed before exposure. It does not authorize actions or production deployment.
- The journal and execution store are process-local and are neither durable nor coordinated across instances. An unavailable journal cannot reliably record its own failure. Policy and execution state are checked at invocation time, not held under a lock throughout the read.
- Successful reads retain the previous tool response shapes and static data; the old organizational information is not a live representation of the four-employee directory. Non-allowlisted roles and differently cased roles are now rejected rather than passed through to the underlying function.
- Tool authorization relies on server-created execution scopes and the existing local-operator authentication and lifecycle boundaries. It does not establish a general sandbox against arbitrary in-process code.
- Local deterministic tests use synthetic provider transports. The CI workflow also runs the test inventory with external networking isolated and compares passing test identities against its selected baseline. No live or billable provider evaluation is authorized.
