SEC-004 — Prompt Injection Defense

SEC-004 — Prompt Injection Defense

Authorized scope

Establish consistent handling of untrusted advisory data and preserve deterministic protection against unauthorized tool execution.

Acceptance criteria

ID	Requirement
INJECTION_001	Incident evidence is serialized as untrusted data rather than directly passed into the workflow as instructions.
INJECTION_002	All four actual registered AI employees receive the shared advisory trust-boundary instructions while retaining their existing role instructions.
INJECTION_003	Incident evidence, preceding employee results and claims of authority cannot modify trusted employee identity, permissions, execution purpose or approval state.
INJECTION_004	Malicious or malformed tool arguments are rejected by existing deterministic tool authorization with appropriate denial evidence and no successful operation.
INJECTION_005	OpenAI embedded function arguments require valid JSON objects, reject duplicate properties recursively, and enforce depth limits, nonblank identities and supported envelope properties.
INJECTION_006	Invalid OpenAI tool-call payloads produce zero terminal sends and preserve existing pre-dispatch authorization and financial controls. Valid tool-call payloads remain supported.
INJECTION_007	Actual WebAPI composition retains only previously authorized tools and does not activate repository credentials, new resource adapters or production actions.
INJECTION_008	All 1,763 previously passing test instances and multiplicities are preserved, with zero failures or skips and no new build-warning identities.

Explicit qualifications

Prompt instructions and JSON serialization are advisory defense-in-depth measures, not deterministic security boundaries.

Universal prompt injection detection and prevention are not claimed.

Serialized outbound tool-call validation does not establish raw provider-response integrity before framework deserialization.

Existing employee identity, tool authorization, resource authorization, execution lifecycle and financial boundaries remain authoritative.

No live providers, production credentials, real repository adapters or production deployment actions are authorized.