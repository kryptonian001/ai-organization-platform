# SEC-001-R1 — Targeted independent acceptance reevaluation

**Evaluation date:** 2026-12-19 (America/Chicago)
**Issue:** [#74 — Employee Identity and Authentication](https://github.com/kryptonian001/ai-organization-platform/issues/74)
**Branch:** `feature/SEC-001`
**Accepted baseline:** `d6d346275fd39ac47fe2a432bf42f57b9b72f9aa`; [CI #129](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50581496372), 1,385 passing test executions.
**Exact implementation revision evaluated:** `0d9c6521d2afc48306e352106dc5a9a27b46d4b8`
**Implementation commit:** `0d9c6521d2afc48306e352106dc5a9a27b46d4b8` — committed and confirmed at `origin/feature/SEC-001` before evaluation changes.
**Disposition: REJECT — TARGETED CORRECTION REQUIRED**

This is a focused reevaluation of F-01 through F-04 in the prior [SEC-001 rejection report](../01-INDEPENDENT-ACCEPTANCE.md). It does not modify the implementation, tests, configuration, dependencies, or CI. It does not authorize merge, production activation, live provider requests, or issue closure. Human approval remains required.

## Summary

F-01 and the commit/push portion of F-04 are corrected: authentication/authorization are registered before `builder.Build()`, the actual test host starts, and the implementation is committed and pushed. I independently dispatched the existing network-isolated CI against the exact implementation SHA.

F-03 is **not corrected**. The protected route group has prefix `/test`, but its five endpoint templates still each begin `/test/...`. The resulting active paths have a repeated `/test/test` prefix. Requests to established paths, including the original usage-record URL, return **404 Not Found**, not the required **401 Unauthorized**. Consequently the 13 authentication executions do not pass, existing HTTP behavior is not preserved, and authentication rejection/zero-send behavior at the established routes is not demonstrated. CI #129 regression comparison confirms 15 previously passing identities are no longer passing. The final recommendation is therefore reject, despite the repaired service-registration order and exact-revision CI dispatch.

## Targeted finding disposition

| Finding | Reevaluation | Evidence |
|---|---|---|
| **F-01 — Authentication registrations after host construction** | **CORRECTED** | In `src/Agents.WebAPI/Program.cs`, `AddAuthentication` and `AddAuthorization` are at lines 41 and 49, before `builder.Build()` at line 298. The actual WebApplicationFactory host initializes and serves requests: focused auth test execution completed without host-start exceptions, and the header-principal test passed. The complete solution also builds in CI. |
| **F-02 — Usage record endpoint outside the protected group** | **POLICY ATTACHED; REQUIRED URL PROBE FAILS** | All five active endpoint mappings now use the `endpoints` route group created at `DevelopmentEndpointExtension.cs:16-18`, with `RequireAuthorization(LocalOperatorAuthenticationHandler.PolicyName)`. There is no active development endpoint mapping outside that group. However, the original usage URL is no longer mapped at that path: the focused anonymous request returned 404 instead of 401. Thus I cannot accept the required original-endpoint authorization check as passing. |
| **F-03 — Duplicate route-group prefix / changed endpoint URLs** | **NOT CORRECTED** | `MapGroup("/test")` is combined with existing templates beginning `/test/` at lines 21, 52, 59, 70 and 99. Source and actual-host HTTP tests establish the incompatibility: the five original URLs return 404, including the original workflow and usage URLs. The active routes are effectively `/test/test/...`; the original URLs are not preserved. No active development mapping bypasses the policy group, but the path change breaks existing behavior and the required tests. |
| **F-04 — Uncommitted/unpushed implementation and no candidate CI** | **COMMIT, PUSH, AND DISPATCH CORRECTED; ACCEPTANCE EVIDENCE FAILS** | The implementation revision is pushed to `origin/feature/SEC-001`. I independently dispatched [CI run 50587883621](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50587883621) (`workflow_dispatch`) and verified its `headSha` is exactly `0d9c6521d2afc48306e352106dc5a9a27b46d4b8`. The build, comparator self-tests, test discovery, and baseline execution succeeded; the current test execution and comparator failed. Exact-revision CI therefore does not establish acceptance or regression preservation. |

## Additional checks

### Development routes and compatibility

The active endpoint set is the same five existing development routes: usage cost, all usage records, usage by execution ID, CTO delegation, and incident workflow. Every active mapping is made through the route group carrying the required local-operator policy. The commented historical mappings are inactive. No other active route in this extension bypasses the group.

The group prefix is not removed from the endpoint templates. Test-host requests at the established URLs return 404. Independently observed outcomes include:

- Anonymous `GET /test/usage/{executionId}`: **404**, not the required 401.
- Anonymous requests in the focused auth suite to `/test/usage`, `/test/usage/{executionId}`, usage cost, delegation and workflow URLs: **404**, not 401.
- Authenticated `GET /test/usage`: **404**, not the expected 200.
- Existing authenticated financial and workflow HTTP tests: fail with 404 at their original URLs in CI.

These 404s demonstrate that the endpoint is not reached at its original path; they are not evidence that authentication denied the original route. At the duplicate-prefix paths, policy metadata is attached in source, but this evaluation did not certify all five doubled paths as acceptable replacements.

### HTTP test callers and assertions

I inspected all changed callers of these development HTTP routes. Existing callers in `FinancialEndpointTests`, `ActualFinancialApplicationTests`, `BillingMetadataApplicationAcceptanceTests`, and **both** HTTP calls in `WorkflowHttpIntegrationTests` now use `SyntheticIntegrationTestHost.CreateOperatorClient`, which configures HTTPS and attaches an explicit synthetic operator authentication header. The diffs replace client construction only; their original endpoint URLs and behavioral assertions remain. No authentication bypass or assertion removal was found.

The retained URLs are precisely why these tests now fail: their assertions were preserved, while the implementation changed the effective route paths. Thus fixture migration is appropriate, but behavior preservation is not achieved.

### Credential configuration and plaintext HTTP

The handler source validates configuration as a 64-character hexadecimal SHA-256 digest and rejects missing/malformed configuration; it checks `Request.IsHttps` and compares digest bytes with `CryptographicOperations.FixedTimeEquals` (`LocalOperatorAuthenticationHandler.cs:32-40, 78-79, 99-117`). The synthetic settings keep the operator test credential separate from the provider test key, and the checked-in production `appsettings.json` has no local-operator digest.

Runtime verification is **incomplete**: the existing missing-configuration test requests `/test/usage`, receives 404 because of the duplicated route prefix, and fails before it can establish fail-closed authentication. There is no malformed-digest runtime test. The handler implementation is fail-closed by source inspection, but do not count this acceptance check as independently passing until the original route works and a malformed-configuration request produces an authentication denial.

No focused test or independent successful probe established the credential-bearing plaintext HTTP outcome. `Program.cs` places `UseHttpsRedirection` before authentication, while the handler itself rejects non-HTTPS requests. HTTPS redirection must **not** be described as preventing exposure of an Authorization header already transmitted over plaintext. This remains an unverified transport limitation; do not send real credentials over HTTP.

### Endpoint rejection and provider-send counts

The auth tests contain assertions for `Unauthorized` and zero `ExternalProviderRequestGuard.RequestCount`. In the R1 run, requests to the original paths return 404; those tests fail at the status assertion before the zero-send assertion is reached. Therefore these executions do not prove authentication rejection before endpoint execution or the requested zero-additional-provider-send behavior. The request-not-found condition itself prevents those old-path endpoints from dispatching, but it is not an authentication proof. No provider request was made to a live provider.

## CI and regression preservation evidence

### Exact-revision CI

The independently dispatched [CI run 50587883621](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50587883621) is a completed `workflow_dispatch` run for exact SHA `0d9c6521d2afc48306e352106dc5a9a27b46d4b8`. The solution build, comparator unit tests (12), discovery, baseline test run and evidence upload succeeded. The current isolated execution failed; the overall run concluded failure. The workflow’s baseline execution recorded 1,385 passed, 0 failed and 0 skipped.

The current execution recorded **1,409 total, 1,382 passed, 27 failed, 0 skipped**. The build step succeeded (no build errors). The push-triggered run [50587849649](https://github.com/kryptonian001/ai-organization-platform/actions/runs/50587849649), on the same SHA, likewise failed in the current test and comparator steps.

### Direct comparison to accepted CI #129

I downloaded CI #129’s CTRF evidence and the exact-SHA workflow_dispatch CTRF report, then ran the unchanged repository comparator `.github/scripts/compare_test_results.py` directly against those two reports. It reported:

```text
Baseline: 1385 tests, 1385 passed
Current: 1409 tests, 1382 passed
Previously passing tests missing or no longer passing: 15 identities
```

The comparator compares counts by passing test name, including parameterized instances. These 15 CI #129 identities lost their previously passing instance:

- `ActualFinancialApplicationTests.COST_058_DevelopmentEndpointCannotUseLegacyContextFreeCostCalculator`
- `FinancialEndpointTests.FIN_HTTP_001_CalculatedCostReturned`
- `FinancialEndpointTests.FIN_HTTP_002_EstimatedCostReturned`
- `FinancialEndpointTests.FIN_HTTP_003_UnknownCostReturned`
- `FinancialEndpointTests.FIN_HTTP_004_MixedCostsReturned`
- `FinancialEndpointTests.FIN_HTTP_006_EmptyExecutionReturns400`
- `FinancialEndpointTests.FIN_HTTP_007_CompleteCostTotalIsAbsent`
- `FinancialEndpointTests.FIN_HTTP_009_KnownZeroCostReturned`
- `FinancialEndpointTests.R3_032_FabricatedRecordedFinancialResultCannotContributeToEndpointSubtotal`
- `FinancialEndpointTests.R3_SRC_006_CrossExecutionDuplicateUsageIsInvalid(requestedExecutionFirst: False)`
- `FinancialEndpointTests.R3_SRC_006_CrossExecutionDuplicateUsageIsInvalid(requestedExecutionFirst: True)`
- `BillingMetadataApplicationAcceptanceTests.R1_DelegationServiceBoundaryCorrelatesFinancialAssignmentAttribution`
- `BillingMetadataApplicationAcceptanceTests.R1_RegisteredWorkflowEndpointCorrelatesUsageAndFinancialResults`
- `WorkflowHttpIntegrationTests.IncidentEndpointCreatesAndReturnsCorrelatedExecution`
- `WorkflowHttpIntegrationTests.IncidentEndpointRestoresContextWhenWorkflowFails`

This is not a test-count-only conclusion: the failed tests retain their baseline identities and assertions and fail against the original endpoint URLs with 404. The CI regression comparator and the independent direct comparison both fail; prior behavior and identity multiplicity are **not preserved**.

### Focused test executions

- `EmployeeIdentityBindingTests`: **11 passed, 0 failed**.
- `LocalOperatorAuthenticationTests`: **1 passed, 12 failed**. The passing in-process check distinguishes the local operator claim from employee/role headers. The 12 HTTP cases fail because established route URLs return 404; none constitutes a successful unauthorized-route proof.
- The required outcome that all **13 authentication executions pass** is not met.

The workflow discovery count included the full expanded inventory; the accepted 1,385-pass comparison above was made from CTRF identity multiplicities, not inferred from the increased inventory count.

## Findings and known limitations

1. **F-03 remains a direct route regression.** Remove the duplicate path prefix while preserving the original endpoints; keep every active route under the required authorization policy. Then rerun the existing actual-host endpoint assertions.
2. **F-02’s requested runtime condition is not established.** At the original usage URL the response is 404 rather than 401. Verify the corrected original route returns 401 anonymously and verify an authenticated synthetic operator can reach it.
3. **Configuration/transport verification remains incomplete.** The handler fails closed for malformed digest and denies non-HTTPS by source, but the existing missing-config assertion is masked by 404 and no malformed-digest/plaintext integration test passes. HTTPS redirection is not a credential-confidentiality control for a request already sent over HTTP.
4. **No zero-send authentication proof was obtained.** Current test requests miss the mapped endpoints; their zero-send assertions do not execute after the 404 failure. Repeat denial checks at the restored paths and confirm the provider guard count remains unchanged.
5. **Full regression preservation fails.** CI #129’s multiset comparison identifies 15 lost previously passing identities, and CI reports 27 failed current executions. No baseline behavior should be accepted on the basis of the 24 additional test executions or successful compilation.
6. **Human identity remains a fixed local subject.** This does not provide multi-operator attribution, external identity, credential lifecycle/rotation, rate limiting, employee-action authorization, or production readiness. No such expansion was authorized by this reevaluation.

## Expenditure and operational boundaries

No live provider request was made; authorized and actual external API expenditure for this evaluation is **$0.00**. CI used its existing network-isolated test discovery and execution workflow. No merge was performed and issue #74 remains open. This report does not authorize further implementation; await human approval.

## Final recommendation

**REJECT — TARGETED CORRECTION REQUIRED.** F-01 is corrected and F-04’s exact commit/push/dispatch requirements are met, but F-02’s original-route runtime check fails, F-03 remains uncorrected, authentication tests do not pass, zero-send denial is unproven, and the CI #129 comparator identifies 15 regressions. Preserve the existing endpoint paths under the protected group, then rerun the focused actual-host authentication and HTTP tests, exact-revision network-isolated CI, and CI #129 identity-multiplicity comparison before requesting another independent reevaluation.

Do not merge `feature/SEC-001` or close issue #74. Await explicit human approval.
