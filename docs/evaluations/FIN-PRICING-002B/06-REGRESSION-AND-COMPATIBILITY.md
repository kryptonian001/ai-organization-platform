# FIN-PRICING-002B regression and compatibility

## Accepted baseline

The accepted R2 commit is an ancestor of initial HEAD, and both commits have the same tracked tree. Before changes, the full detailed CLI test run passed all 816 executions. Its CTRF report records each passed execution, including theory cases. That report is the baseline for the repository's existing named-multiset comparator.

The comparator's own 12 Python unit tests passed using a session-local Python runtime. A separate actual before/after comparison of the baseline and final CTRF reports passed: 816/816 previously passing named executions remain passing, with 848 total final executions.

## Existing behavior that requires deliberate compatibility

`IModelPricingCatalog.Find` has no input-token, region or currency argument. Existing tests require case-insensitive provider matching and selection of the latest effective legacy definition. `UsageCostCalculator` checks that input is known before calling this method, rejects values above the legacy maximum, and computes the established ordinary/cached/output formula. Application startup and existing tests also call the context-free method. A new exact, context-aware resolution API must not treat a missing token count as zero or present the legacy lookup as proof of context-aware pricing.

The checked-in configuration tests require exactly two legacy entries, both bounded at 272,000 input tokens, and preserve the original Standard/Fast identifiers. The new snapshots use distinct IDs in the same catalog and preserve those records. Overlapping legacy and new rates are checked for consistency, but the context-free legacy API and existing cost consumer have not been migrated. As a result, the legacy consumer cannot use long-context or cache-write rates; its existing estimated treatment of incomplete metadata remains a limitation. See the implementation document for the smallest safe migration.

`ProcessingTierFinancialTests.FIN_TIER_007_UnsupportedContextIsUnknown`, `ProcessingTierFinancialTests.FIN_TIER_009_LunaStandardArithmetic`, and `UsageCostCalculatorTests.FIN_CALC_001_CalculatesExactCost` exercise accepted financial behavior. `ProviderRequestPolicyTests.POLICY_003_UnauthorizedProvidersAreRejected`, `POLICY_004_UnauthorizedModelsAreRejected`, and `POLICY_005_UnauthorizedTiersAreRejected` exercise the separate provider gate. `InputBoundApplicationAcceptanceTests.ProductionAllowEstimatesStartupIsRejected` checks the production estimation activation interlock.

## Isolation

The repository's network-isolated procedure was not executed: its Linux `sudo unshare` prerequisites and .NET runtime are not all available in the existing WSL environment. Synthetic credentials and a loopback proxy are not equivalent to OS-level network isolation.
