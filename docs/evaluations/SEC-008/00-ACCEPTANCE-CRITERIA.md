ID	Acceptance criterion
AUDIT_001	Existing journal append and retrieval semantics are preserved.
AUDIT_002	Every appended entry receives a unique contiguous sequence and correct previous-hash linkage.
AUDIT_003	A valid empty or populated evidence snapshot passes integrity verification.
AUDIT_004	Altered entries, sequence changes, invalid hashes, reordered or removed entries and inconsistent snapshot metadata fail integrity verification.
AUDIT_005	Concurrent appends preserve every entry and produce a valid chain.
AUDIT_006	Previously returned snapshots remain unchanged by subsequent journal appends.
AUDIT_007	Approval evidence preserves trusted approval IDs, action IDs, subjects, revisions, evidence digests and transition status. Unknown or untrusted targets must not become trusted approval snapshots.
AUDIT_008	Authentication challenges and forbidden responses record safe denial evidence without revealing credentials, executing protected actions or sending provider requests.
AUDIT_009	Security reports reuse RUN-008 execution, assignment and usage evidence and include only security events matching the requested execution.
AUDIT_010	Unbound events remain independently reportable and are not attributed to an unrelated execution.
AUDIT_011	Missing evidence readers and invalid journal chains prevent an integrity-verified report.
AUDIT_012	Denied and failed operations are identified for security review without misclassifying all successful or cancelled operations as incidents.
AUDIT_013	Actual WebAPI composition uses the existing singleton journal and report reader across both supported provider configurations. No new routes, tools or action execution authority are introduced.
AUDIT_014	All 2,065 previously accepted passing instances, including identity multiplicities, are preserved. All new deterministic tests pass with zero failures/skips, zero build errors and no added warning identities.
AUDIT_015	Process-local operation, unkeyed hash-chain limitations, restart loss, lack of external anchoring, absence of cross-store atomicity and deferred comprehensive incident management are documented. No live provider requests are authorized.

Interpretation constraints
- Do not interpret hash chaining as protection against a privileged attacker capable of rewriting the entire journal.
- Do not require a new persistence layer.
- Do not require every possible application failure to generate a security incident.
- Do not interpret an audit record of human approval as evidence that production deployment occurred.
- Do not expand existing authorization policies.