ID	Requirement
ISOLATION_001	Workspace requests expose only allowlisted operation, workspace ID and pinned revision, without arbitrary executable, command, argument, path or environment inputs.
ISOLATION_002	Only the three defined workspace operations are admitted. Unknown operations fail closed.
ISOLATION_003	Software Engineer may perform implementation checks; QA Engineer may perform independent validation. CTO, SRE and cross-role operations are denied.
ISOLATION_004	Existing trusted organization, employee, initiating operator, active execution and running assignment authorization is enforced.
ISOLATION_005	Exact independently approved resource scope, role-specific workspace and pinned revision are required.
ISOLATION_006	Workspace access permission and the additional execution capability are both required.
ISOLATION_007	The gateway constructs a trusted immutable execution plan with fixed executable and arguments and mandatory isolation requirements. No caller can override the plan.
ISOLATION_008	Denied operations produce zero terminal invocations. A missing terminal fails closed.
ISOLATION_009	An authorized synthetic operation produces exactly one terminal invocation, preceded by correlated authorization audit evidence.
ISOLATION_010	Authority is revalidated before terminal dispatch and before result delivery. Invalidated authority prevents dispatch or delivery as applicable.
ISOLATION_011	Cancellation and the application deadline prevent further dispatch or result delivery as applicable; no retry or alternate execution route exists.
ISOLATION_012	Null or malformed terminal evidence is rejected. Valid nonzero exit evidence never indicates successful validation.
ISOLATION_013	Audit failures prevent dispatch or result delivery as applicable. Audit records do not disclose rejected raw workspace arguments, revision strings or terminal output.
ISOLATION_014	Actual WebAPI composition contains the guarded gateway for all four employees, no operational workspace terminal, no newly exposed agent execution tools or endpoints, and no default resource grant.
ISOLATION_015	All 2,008 baseline passing instances and their multiplicities remain. New tests pass with zero failures, skips, build errors or new warning identities.

Explicit scope limitations
Include these in the acceptance document:
- Logical execution authorization is not physical container isolation.
- No untrusted process is executed during SEC-007.
- Actual Docker terminal, image selection, resource enforcement and process termination belong to INFRA-001.
- Actual isolated source changes belong to ENG-001.
- Actual candidate workspace materialization and independent QA evidence belong to QA-001.
- Returned evidence digests are not independently verified physical artifacts.
- Current authorization is limited to existing approved pinned revisions; candidate revision authorization is not silently introduced.
- The application deadline does not guarantee underlying process termination.
- Per-workspace physical locking, cleanup and operational aggregate command quotas remain activation prerequisites.
- No restart-safe or distributed state is introduced.
- Production deployment and live provider expenditure remain prohibited.