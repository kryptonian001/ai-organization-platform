# 7. Regression Mapping

## META-066

- Source: `tests/AgentEvaluationTests/Financial/PricingMetadata/BillingMetadataApplicationAcceptanceTests.cs`
- Method: `META_066_through_068_UnauthorizedModelAndGatewayNeverReachTerminalTransport`
- Cases: `gpt-4o` model override.
- Assertion: `InvalidOperationException`, zero terminal sends, Failed usage record.

## META-067

- Source: same test method above.
- Assertion: `transport.SendCount == 0`.

## META-068

- Source: same test method and `META_062_through_069_FailureGatewayAndActivationInterlockRemainUnknownAndEffective`.
- Assertion: runtime model remains `gpt-6-luna` and tier remains Standard.

## META-069

- Source: `tests/AgentEvaluationTests/Security/InputBoundApplicationAcceptanceTests.cs`
- Method: `EstimatedRequestRecordsProviderUsageAndPreservesCorrelation`
- Plus: `EstimatedRequestWithoutReportedUsageKeepsUsageUnknown`
- Assertion: estimated input metadata does not replace provider-reported usage and unknown usage remains unknown.
