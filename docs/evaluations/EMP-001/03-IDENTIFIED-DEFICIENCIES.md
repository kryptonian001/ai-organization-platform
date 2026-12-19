# EMP-001 — Identified deficiencies

These findings apply to the uncommitted snapshot identified in [implementation verification](01-IMPLEMENTATION-VERIFICATION.md). Severity describes the EMP-001 MVP impact, not an assertion of a demonstrated external exploit.

## High — application composition cannot supply the employee directory

`src/Agents.WebAPI/Program.cs:36-45` registers only `IEmployeeDirectoryStore`; lines 271-274 require `EmployeeDirectory` and invoke the binding. No directory registration exists in the source snapshot. Microsoft DI cannot resolve an unregistered concrete service through `GetRequiredService`, so an otherwise-valid host fails before employee/financial reconciliation; synthetic hosts at `tests/AgentEvaluationTests/Infrastructure/SyntheticIntegrationTestHost.cs:126-144` also only replace the store. This is a material MVP blocker and likely affects existing actual-host regression tests; its precise regression count is unmeasured because tests were not run.

## High — JSON adapter cannot load any valid manifest

`src/Organization.Infrastructure/Employees/JsonEmployeeDirectoryStore.cs:35-38` validates root property `OrginizationId` but reads `OrganizationId`. Strict root-property validation prevents satisfying both expectations, so even `configuration/employees/employees.example.json` cannot load. This independently blocks durable identity and restart reconstruction. File/read/JSON failures fail closed, but a system that always fails is not a successful implementation of persistence.

## High — owner provisioning is not required by the checked-in defaults

`src/Agents.WebAPI/appsettings.json:9-11` supplies an absolute developer-machine path to the checked-in example. The null check at `Program.cs:40-41` therefore does not detect absence of a separately owner-provisioned path when the default configuration is loaded. On the named machine the default would select example IDs if the other defects were corrected; elsewhere the path is nonportable and likely unreadable. There is no evidence this checked-in sample is owner-approved identity authority. Requiring explicit trusted configuration, not broader employee administration, is part of the stated MVP.

## High — acceptance and regression evidence is missing

The only new tests, `EmployeeDirectoryTests.FixedEmployeesResolveByTrustedKey` and `UnknownKeysAreRejected` (`tests/AgentEvaluationTests/Employees/EmployeeDirectoryTests.cs:10-40`), use `SyntheticEmployeeDirectoryStore`; neither validates the real JSON adapter, reconciliation, independent hosts, inactivity, or deny-with-zero-sends. No focused or complete current test run could be performed with the required isolation. Existing discovery comparison preserves baseline discovery entries but cannot establish preservation of all 1,306 passing execution instances. This is a verification blocker independently of the source defects, not evidence that all unexecuted tests fail. Required targeted executable evidence includes actual JSON reconstruction, invalid inputs, mappings, and real WebAPI composition/denial with a synthetic send counter, followed by isolated full regression and existing comparator.

## Medium — no immutable implementation revision for independent reproduction

The branch points at baseline `bab5f0a3733e3ce40b90221393d625c3c8fd83f9` and all feature changes were uncommitted during review. Blob/diff fingerprints record what was inspected but do not publish those changes or make them available to GitHub Actions. A documentation-only commit does not fix that provenance gap. The human implementation must have a reviewable revision and a CI run on that exact revision before acceptance.

## Deferred limitations, not additional EMP-001 blockers

The file manifest is configuration, not a mutable multi-user employee database. Existing financial reservations and accounting remain process-local and are not made durable or distributed by employee IDs. SEC-GOV-001's authenticated ingress, assignment and action authorization, isolated tools, independent QA and human approval remain separately gated future work. Dynamic provisioning, SQL/EF, generalized permission systems, live provider verification and financial subsystem expansion are not required to correct the defects above. No finding asserts a newly introduced financial bypass or an externally exploitable route.
