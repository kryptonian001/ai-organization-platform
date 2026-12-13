# Test Results: FIN-BOUND-002E-B-R1

## Reviewed Baseline

- Branch: `feature/FIN-BOUND-002E`
- Reviewed commit: `9abbdfeaf818cabea0d5ade39880274600843e30`
- Reported executions: 724 passed, 0 failed, 0 skipped.

## R1 Verification

- `dotnet restore src/AIOrganizationPlatform.slnx`: succeeded.
- `dotnet build src/AIOrganizationPlatform.slnx --no-restore`: succeeded; 0 errors; 33 existing xUnit analyzer warnings, with none in the three R1 test files.
- The initial R1 run passed 744, but the CI comparator identified four missing baseline test instances; those original tests were restored.
- After restoration, `dotnet test tests/AgentEvaluationTests/AgentEvaluationTests.csproj --no-build --no-restore --output Detailed --show-test-results all`: 748 passed, 0 failed, 0 skipped.
- A multiset comparison of passing names in the captured 724-test baseline and 748-test detailed output found 0 missing baseline instances. The CI CTRF comparator was not rerun locally.
- Test executions beyond the reviewed baseline: 24.
- External provider requests: 0.
- API expenditure: $0.

Network-isolated recording/guard terminal handlers were used. No authenticated provider request was made.
