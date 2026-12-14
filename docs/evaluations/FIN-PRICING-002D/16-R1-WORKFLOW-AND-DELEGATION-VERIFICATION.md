# FIN-PRICING-002D-R1 - Workflow and Delegation Verification

## Registered incident workflow

`BillingMetadataApplicationAcceptanceTests.R1_RegisteredWorkflowEndpointCorrelatesUsageAndFinancialResults` exercises the registered incident workflow through the application composition with a synthetic OpenAI transport. It verifies four provider sends, four usage records, and four financial records. Every financial record is matched to its usage request and checked for execution, assignment, employee, provider request and completion identity. Workflow requests are unassigned, and the test verifies that this remains null rather than fabricating an assignment.

The resulting costs are `Unknown` with null totals. The synthetic response does not supply qualifying terminal billing evidence through the registered integration path. This preserves the accepted streaming/provider metadata limitation; the test does not upgrade the workflow to calculated merely because a synthetic transport exists.

## Delegation boundary

`BillingMetadataApplicationAcceptanceTests.R1_DelegationServiceBoundaryCorrelatesFinancialAssignmentAttribution` executes a synthetic CTO delegation with a single SRE assignment. It verifies three provider sends and three paired usage/financial records. Each pair preserves employee, execution and assignment identity. The SRE usage record carries the returned assignment identity; CTO orchestration calls remain unassigned. All three financial records are `UnsupportedBillingEvidence` with null totals because the synthetic delegation responses do not establish supported billing evidence.

## Test and transport boundary

Both tests use the registered application/DI composition and replace outbound provider transport with `SyntheticOpenAIBillingTransport`. They do not call a live provider, calculate invoice charges, or prove official provider cache-write behavior. Their purpose is call-count and financial-attribution verification across actual workflow and delegation boundaries.

The R1 project test run passed these cases as part of 1,060 passing deterministic executions. API expenditure was $0.00. The local Windows run did not provide process-wide network isolation; isolated CI remains unverified.
