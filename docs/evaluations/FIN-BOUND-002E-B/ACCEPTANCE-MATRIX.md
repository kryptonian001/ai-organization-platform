# Acceptance Matrix: FIN-BOUND-002E-B-R1

| Requirement | Disposition | Evidence |
|---|---|---|
| Chat Completions retained | Preserved | No production files changed in R1 |
| Production AllowEstimates interlock | Preserved | `ProductionAllowEstimatesStartupIsRejected`; production VerifiedOnly rejection test remains |
| Estimated transport below/equal ceiling | Covered | `EstimatedAssessmentBelowOrAtCeilingIsTransmitted` |
| Estimated transport over ceiling/malformed assessment | Covered | `EstimatedAssessmentAboveCeilingIsRejectedWithoutConsumption`; `MalformedEstimatedAssessmentIsRejectedWithoutConsumption` |
| Transport byte isolation, expiry, cancellation | Covered | `EstimatedCalculatorCannotMutateOutgoingValidatedBytes`; `AuthorizationExpirationDuringEstimatePreventsTransmissionAndConsumption`; `CancellationDuringEstimatePreventsTransmissionAndConsumption` |
| Streaming and non-streaming estimated transport | Covered | `EstimatedRequestsPreserveStreamingMode(false/true)` |
| Actual estimator in application composition | Covered | `ActualSerializedRequestIsEstimatedAndTransmitted(false/true)`; `ActualEstimatorRejectsAboveCeilingBeforeTerminalAndConsumption(false/true)` |
| Estimate ceiling boundaries | Covered | `EstimateBelowCeilingIsAccepted` (16383/16384 and 512/512); `EstimateExactlyAtDefaultCeilingIsAccepted`; `EstimateAboveCeilingIsRejected` (16385/16384 and 513/512) |
| Actual usage, unknown usage and streaming aggregation | Covered | `EstimatedRequestRecordsProviderUsageAndPreservesCorrelation`; `EstimatedRequestWithoutReportedUsageKeepsUsageUnknown`; `EstimatedStreamingUsageAggregationRecordsProviderCountsOnce` |
| Correlation, tool loop, rejection and execution semantics | Covered | `ActualEstimatorReevaluatesEachToolLoopRequestWithoutDuplicateAccounting`; `EstimatedRejectionRecordsNoProviderUsage`; `EstimatedExecutionCancellationRetainsCancelledSemanticsWithoutDuplicateRecords` |
| Dependency changes | None | No package or project changes |
| Production source changes | None | R1 changes are tests and evidence only |
| Provider requests / expenditure | None | All execution uses recording or test-only terminal handlers; 0 external requests and $0 API spend |
