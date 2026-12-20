# SEC-001 — Independent acceptance evaluation

**Evaluation date:** 2026-12-19 (America/Chicago)
**Issue:** [#74 — Employee Identity and Authentication](https://github.com/kryptonian001/ai-organization-platform/issues/74)
**Branch:** `feature/SEC-001`
**Accepted starting revision:** `d6d346275fd39ac47fe2a432bf42f57b9b72f9aa`
**Candidate implementation revision:** **Unavailable.** At evaluation time `HEAD` and `origin/feature/SEC-001` both point to the accepted starting revision. The implementation changes inspected are uncommitted local working-tree changes; there is no candidate commit SHA to identify or verify as pushed.
**Disposition: REJECT — TARGETED CORRECTION REQUIRED**

This evaluation does not authorize implementation changes, merge, issue closure, production activation, live provider requests, or further API expenditure. The human developer remains the implementation authority. Only this evaluation document is added by the evaluator.

## Executive finding

The working-tree implementation is in scope and shows a sound separation between a local human-operator principal and server-resolved employee identity. The employee identity-binding unit tests pass, and the complete solution builds locally. However, the authentication implementation cannot currently start: `AddAuthentication` and `AddAuthorization` are registered on `builder.Services` after `builder.Build()`. Running the 13 focused actual-host authentication test executions produced **0 passed and 13 failed**, all failing with `InvalidOperationException: The service collection cannot be modified because it is read-only` at authentication registration.

Source inspection also finds that the existing `GET /test/usage/{executionId:guid}` route remains mapped directly on `app`, outside the authorization-required route group. It therefore has no `RequireAuthorization` metadata. Further, routes moved into `MapGroup("/test")` retain their existing `/test/...` route templates, so the group prefix is combined with the old prefix and changes those endpoint paths. These are material authentication and compatibility defects; the host failure prevents runtime probes from reaching the routes.

No pushed implementation revision or exact-revision CI result exists. The evaluator did not dispatch CI for the base SHA because that would test the accepted baseline, not the candidate implementation. The full baseline-identity comparator was not run against a candidate report. Thus preservation of every CI #129 passing identity and its original behavior is not established.

## Scope and evidence reviewed

The implementation snapshot inspected consists of working-tree changes to:

- `src/Agents.WebAPI/Program.cs`
- `src/Agents.WebAPI/Extensions/DevelopmentEndpointExtension.cs`
- `src/Agents.WebAPI/Security/LocalOperatorAuthenticationHandler.cs` (untracked at evaluation time)
- `src/Organization.Application/Services/Employees/EmployeeIdentityBinding.cs`
- `tests/AgentEvaluationTests/Security/LocalOperatorAuthenticationTests.cs` (untracked)
- `tests/AgentEvaluationTests/Employees/EmployeeIdentityBindingTests.cs` (untracked)
- `tests/AgentEvaluationTests/Infrastructure/SyntheticIntegrationTestHost.cs`
- `tests/AgentEvaluationTests/Financial/ActualFinancialApplicationTests.cs`
- `tests/AgentEvaluationTests/Financial/FinancialEndpointTests.cs`
- `tests/AgentEvaluationTests/Financial/PricingMetadata/BillingMetadataApplicationAcceptanceTests.cs`

The governing references reviewed were issue #74, [ARCH-007](../ARCH-007/01-MAF-ARCHITECTURE-DECISION.md) and its independent acceptance, [SEC-GOV-001](../SEC-GOV-001/01-MINIMUM-AGENT-GOVERNANCE-ARCHITECTURE.md) and its independent acceptance, and the accepted [EMP-005 R2 employee-foundation evaluation](../EMP-005/R2/01-FINAL-INDEPENDENT-ACCEPTANCE.md). The existing CI workflow and its unchanged `.github/scripts/compare_test_results.py` comparator were inspected.

No source, test, application configuration, dependency, or workflow file was modified by this evaluation.

## Architectural alignment

The intended boundary is consistent with the accepted architecture: WebAPI is the composition root; local operator authentication is separate from employee identity; employee identity resolution is in the application layer; the employee directory supplies active status and canonical agent keys; and the separately approved financial identity mapping supplies the independent organization/employee association. The approach does not add an external identity platform, a generalized policy engine, employee-action authorization, new operational routes, or a provider integration.

The local authentication handler derives only a fixed `local-human-operator` name-identifier claim. It does not derive employee identity or role from request claims. `EmployeeIdentityBinding.ResolveActive` uses an exact registered agent key, checks organization identity, requires an active directory employee, and compares the directory employee ID with the approved financial mapping. The focused employee-binding tests cover known, unknown/noncanonical, inactive, mismatched employee, and mismatched organization cases; all 11 executions passed locally.

This intended alignment does not offset the actual-host startup failure, authorization gap, or route incompatibility below. In particular, per SEC-GOV-001, model output and role strings are not authority, and enforcement must occur on every actual route before effects.

## Acceptance criteria matrix

| # | Criterion | Result | Independent evidence and qualification |
|---:|---|---|---|
| 1 | Existing development endpoints require explicit local operator authentication. | **FAIL** | `DevelopmentEndpointExtension.MapDevelopmentEndpoints` maps `/test/usage/{executionId:guid}` through `app.MapGet`, outside the group requiring the local-operator policy. The route has no authorization metadata and exposes usage records. The other routes are moved into a `/test` group while retaining `/test/...` templates, changing their effective paths. Host startup failure prevented runtime route verification. |
| 2 | Missing, invalid, malformed, and duplicate credentials are rejected. | **PARTIAL / NOT EXECUTABLE** | Handler source returns no authentication result for missing Authorization and fails for invalid/multiple values; the policy requires an authenticated principal. The focused tests include anonymous, malformed, wrong and repeated Authorization values, but all 13 actual-host executions fail before requests can be tested. |
| 3 | Missing or malformed credential configuration cannot enable anonymous access. | **SOURCE PASS; TEST BLOCKED** | The handler rejects configuration unless it decodes to exactly 32 bytes; there is no anonymous fallback in its authentication scheme. The test fixture includes a missing-configuration test, but authentication tests fail during host initialization. A malformed-configuration runtime test is not present. |
| 4 | Credentials are not checked into production configuration, logged, included in prompts, or reused from provider secrets. | **PASS, LIMITED TO INSPECTED TREE** | `src/Agents.WebAPI/appsettings.json` contains no local-operator credential or digest. The credential has its own `Security:LocalOperator:CredentialSha256` key; the handler’s failure text is generic and its code does not log or prompt with credentials. The synthetic bearer token and digest are in the test fixture, separate from the provider test key. No deployment secret store or rotation procedure was reviewed or established. |
| 5 | Authentication requires HTTPS and compares credential digests in constant time. | **PARTIAL** | The handler checks `Request.IsHttps` and uses `CryptographicOperations.FixedTimeEquals` for equal-length SHA-256 digests. The pipeline places HTTPS redirection before authentication, which redirects HTTP rather than proving that credential-bearing HTTP requests are rejected at ingress. No HTTP transport test ran; do not treat redirection as protection for a credential already sent over plaintext. |
| 6 | Human operator identity is distinct from employee identity. | **PASS WITH LIMITATION** | The local authentication principal has the fixed subject `local-human-operator` and does not issue employee or role claims. Employee IDs come from the separate directory/mapping path. The current singleton subject does not provide distinct attribution for multiple human operators. |
| 7 | Request headers, JSON bodies, role strings, and model outputs cannot establish trusted employee identity. | **SOURCE PASS; HOST TEST BLOCKED** | The authentication handler creates its own principal; employee binding takes the server-registered agent key and trusted directory/mapping, not request data or model output. A test attempts employee/role header spoofing but cannot execute because host startup fails. No independent end-to-end JSON/model spoof probe ran. |
| 8 | Trusted employee identity uses exact registered agent key, active directory employee, and independent approved financial identity mapping. | **PASS IN SOURCE; PARTIAL RUNTIME EVIDENCE** | `Program.cs` resolves the keyed registered agent through `EmployeeIdentityBinding.ResolveActive`; the helper checks organization, exact map key, active directory entry, and exact mapped employee ID. Startup also validates the full directory/mapping. The accepted employee foundation treats these separately. Eleven focused helper tests passed, but WebAPI composition was not runnable. |
| 9 | Unknown, inactive, noncanonical, mismatched employee, and mismatched organization identities are denied. | **PASS FOR HELPER; COMPOSITION UNVERIFIED** | The helper rejects these cases; the 11 local employee-binding tests passed, including unknown/case/whitespace keys and mismatches. Authentication/route composition remains unverified because of the startup exception. |
| 10 | Authentication rejection occurs before endpoint execution and causes zero additional synthetic provider sends. | **FAIL / NOT VERIFIED** | The intended middleware order is authentication then authorization before endpoint execution, and the new tests assert zero guard sends. The application cannot start with the current registration order, so those assertions did not run. The ungrouped usage endpoint is not authorization-protected. No claim of zero sends is based on the failed tests. |
| 11 | Financial authorization, reservation, settlement, pricing, and provider-dispatch protections are preserved. | **SOURCE PASS; FULL REGRESSION UNVERIFIED** | The implementation diff does not edit the financial enforcement components or provider transport. Financial HTTP test callers were updated to supply explicit synthetic operator credentials without removing their assertions. The complete suite and exact candidate CI were not run; preservation is not certified. |
| 12 | Existing development routes remain unavailable in Production. | **PASS IN SOURCE** | `Program.cs` still maps development endpoints only inside `if (builder.Environment.IsDevelopment())`. No route is mapped by this extension in Production. Candidate runtime tests did not start. |
| 13 | Existing HTTP test fixtures provide explicit synthetic credentials rather than bypassing authentication. | **FIXTURE PASS; EXECUTION FAIL** | The shared fixture supplies a deterministic synthetic token and separately configured digest; `CreateOperatorClient` attaches an explicit synthetic authorization header. The new tests use the actual registered authentication handler; no test authentication bypass was introduced. The actual-host tests fail before exercising it. |
| 14 | Every previously passing test identity and original behavior are preserved, including multiplicity. | **NOT ESTABLISHED; ROUTE REGRESSION FOUND** | There is no committed/pushed candidate revision, candidate CI run, candidate CTRF report, or comparator result. The existing comparator counts passing-name occurrences as a multiset, but no candidate report was available. Route grouping also changes the existing endpoint templates, and one existing usage route remains public. Increased local test count or the 11 passing unit tests cannot establish baseline preservation. |
| 15 | No unrelated implementation or architecture expansion occurred. | **PASS WITH ROUTE-SCOPE QUALIFICATION** | The observed changes are limited to local authentication, employee identity binding, related synthetic fixtures and the relevant HTTP tests. No dependency, configuration, CI, provider or architecture subsystem expansion was observed. The changed route composition is not a justified expansion and must be corrected while preserving existing paths. |

## Findings and deficiencies

### F-01 — Authentication service registration occurs after host construction

**Severity: Critical for this implementation; confirmed.** `Program.cs` calls `builder.Build()` before `builder.Services.AddAuthentication(...)` and `AddAuthorization(...)`. The focused test run produced 13/13 failures with `InvalidOperationException: The service collection cannot be modified because it is read-only`, at `Program.cs` authentication registration. Therefore the application host cannot initialize this implementation, and no authentication behavior can be accepted.

### F-02 — Existing usage-record route is outside the protected route group

**Severity: High; source-confirmed, runtime probe blocked.** The previous `GET /test/usage/{executionId:guid}` mapping remains `app.MapGet(...)` rather than a member of the authorization-required group. It has no `RequireAuthorization` metadata. Once the startup issue is corrected, this route can serve usage records without operator authentication unless the mapping is moved under the policy or independently protected.

### F-03 — Secured route templates retain the group prefix

**Severity: High for route behavior; source-confirmed, runtime probe blocked.** The implementation creates `MapGroup("/test")`, then maps the existing `/test/...` route templates inside it. Route-group prefixes combine with the mapped templates, so the secured routes move from their established `/test/...` paths to paths with a repeated `/test` prefix. Existing clients and the new tests target the old paths. Preserve the established paths while applying the policy and add an actual-host route assertion after startup is corrected.

### F-04 — Candidate commit, CI and regression evidence are absent

**Severity: Blocking acceptance evidence.** The implementation changes are only uncommitted working-tree changes. `HEAD` and the remote branch remain at `d6d346275fd39ac47fe2a432bf42f57b9b72f9aa`. There is no exact candidate revision for GitHub CI, no candidate workflow artifact, and no candidate result for `.github/scripts/compare_test_results.py`. No workflow dispatch was performed against the base SHA because it would not evaluate the candidate. Baseline identity and multiplicity preservation remain unproven.

## Independent validation evidence

### Accepted baseline

The evaluator verified GitHub Actions **CI #129**, successful on accepted starting revision `d6d346275fd39ac47fe2a432bf42f57b9b72f9aa`: [run #129](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50581496372). It is the baseline, not candidate evidence. The accepted baseline values supplied for this evaluation are **1,385 passing test executions, 0 failed, 0 skipped, 0 build errors, and 34 existing warnings**.

### Local candidate-snapshot checks

- Complete solution build: **successful** using the Visual Studio build runner.
- `AgentEvaluationTests.Employees.EmployeeIdentityBindingTests`: **11 passed, 0 failed**.
- `AgentEvaluationTests.Security.LocalOperatorAuthenticationTests`: **0 passed, 13 failed**. Every reported failure occurs while starting `Program` because the service collection is read-only when authentication services are added after `builder.Build()`.
- Full suite, network-isolated discovery, full candidate execution and test-identity comparison: **not run**. The candidate is not committed/pushed, the focused host cannot start, and the approved workflow must run against an exact candidate commit. The failed subset is not a proxy for full regression preservation.

The checked-in workflow `.github/workflows/ci.yml` provides the approved network-isolated discovery and test execution path, and the existing comparator `.github/scripts/compare_test_results.py` preserves passing-test multiplicity. No exact implementation revision was available to dispatch. No live provider request was performed; the evaluation made no provider request and incurred **$0.00** external API expenditure.

## Authentication and identity limitations

- This is a fixed local operator principal, not an external identity provider or multi-user attribution system. No employee-action authorization or assignment authorization is added by this implementation.
- A configured digest is required; the checked-in application settings do not supply one. Operators need a secure out-of-band provisioning and rotation procedure before any local use. The implementation does not validate credential entropy or provide rate limiting, revocation, or rotation.
- The HTTPS check and constant-time digest comparison are present in source, but credential-bearing HTTP ingress was not tested. HTTPS redirection does not erase exposure of an Authorization header already sent over HTTP.
- The employee foundation is process-local configuration and an independent approved financial mapping; this evaluation does not establish durable identity storage, runtime human-to-employee assignment, or production readiness.
- No production endpoint, live provider permission, budget change, or expenditure authority is granted.

## Final recommendation

**REJECT — TARGETED CORRECTION REQUIRED.** Correct F-01 through F-03, then commit and push the implementation. Run the existing network-isolated CI workflow on that exact implementation revision, verify build/test totals and compare the candidate CTRF report with CI #129 using the unchanged multiset comparator. Repeat the actual-host authorization and zero-send checks against the established endpoint paths before requesting a new independent acceptance evaluation.

This document is an independent evaluation only. Do not merge `feature/SEC-001`, close issue #74, modify the human implementation, or infer approval from this recommendation. Await explicit human approval.
