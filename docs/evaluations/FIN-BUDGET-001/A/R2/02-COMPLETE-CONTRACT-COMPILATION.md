# FIN-BUDGET-001A-R2 complete contract compilation and deterministic checks

## Compilation evidence

- SDK: `11.0.101`.
- Target framework: `net10.0`, matching repository projects.
- Project references: the actual `src/Organization.Contracts/Organization.Contracts.csproj` and `src/Organization.Application/Organization.Application.csproj`; the latter normally references Contracts.
- Isolated harness: `C:\Users\josep\AppData\Local\Temp\fin-budget-001a-r2-contracts\` (outside the tracked repository).
- Normative source: all C# fenced declarations extracted from `../05-BUDGET-CONTRACT-SPECIFICATION.md` into separate source files matching their file-scoped namespaces.
- Proposed type inventory: 38 public declarations: `BudgetPeriod`, `BudgetIdentityMapping`, `BudgetPolicyApprovalProvenance`, `ImmutableBudgetPolicyCollection`, `BillableCostDimension`, `RequestCostBoundCoverageEvidence`, `TrustedRequestCostBoundPolicy`, `BudgetReservationHandle`, `UsageExecutionContextSnapshot`, `PreDispatchCorrelation`, `MonetaryBoundProvenance`, `BudgetReservationRequest`, `BudgetReservationStatus`, `BudgetReservationDisposition`, `BudgetReservationResult`, `AuthorizationConsumptionEvidence`, `DispatchDisposition`, `DispatchAuthorizationResult`, `BudgetOperationDisposition`, `BudgetOperationResult`, `ProviderDispatchObservation`, `BudgetSettlementEvidence`, `BudgetSettlementDisposition`, `BudgetSettlementResult`, `SettlementConflictEvidence`, `BudgetFinancialIncident`, `IncidentResolutionEvidence`, `FinancialExposureComponents`, `BudgetReservationSnapshot`, `BudgetAuditEventKind`, `BudgetAuditEvent`, `BudgetAccountSnapshot`, `RequestCostBoundPolicyQuery`, `IRequestCostBoundPolicyResolver`, `IBudgetReservationStore`, `IBudgetReservationService`, `ITrustedBudgetSettlementService`, and `IBudgetProviderRequestAuthorizationContext`.
- Proposed-domain stubs: none. Declarations excluded: none. Test-only implementation doubles: none. The proposed authorization interface extends the existing real interface; no duplicate replacement of an existing type is compiled.
- Extracted-source manifest and SHA-256 hashes: `extracted-source-manifest.txt` in the harness directory. Raw final build output and exit code: `final-compiler-output.txt` and `final-compiler-exit-code.txt` in the same directory.

Successful compile command:

```text
dotnet build C:\Users\josep\AppData\Local\Temp\fin-budget-001a-r2-contracts\BudgetContractHarness.csproj --no-restore --verbosity minimal
```

Exit code: `0`. Compiler warnings: `0`. Compiler errors: `0`.

## Deterministic contract checks

Command:

```text
dotnet run --project C:\Users\josep\AppData\Local\Temp\fin-budget-001a-r2-contracts\BudgetContractHarness.csproj --verbosity minimal
```

Result: exit code `0`; **50 assertions passed**. Executed checks cover:

- Budget period default/constructor validity, UTC month conversion, exact inclusive start/exclusive end, December 9999, equality and ordering.
- One-organization identity mapping, one-to-one mapping validation, exact allocation identities, duplicate policy/month rejection, missing month, wrong organization, approval-before-admission and exact approval time, effective-start and expiry boundaries, valid synthetic policy selection, production authorization rejection, and frozen policy evidence.
- First-dispatch disposition `MayTransmit`, every other defined disposition false, and invalid/default disposition rejected.
- Four-bucket available calculation, negative availability, checked arithmetic overflow, current/carry exclusivity and dispute-vs-ordinary-hold exclusivity.
- Nullable reservation identity for a pre-reservation rejection, no owner-token property on reservation/account snapshots, explicit account period, balance calculation and defensive copying of reservation, audit, and incident-resolution evidence.

No assertions exercise reservation-store operations, concurrency, provider gate integration, transport, settlement integration, suspension mutation, real composition, or external exactly-once behavior. Those remain for B–E. This is not implementation or production acceptance.

## Reproducibility details

The harness project definition, extracted authoritative declaration files, 50-check executable, manifest, raw compiler output and exit status are retained in the temporary directory listed above. The normative document SHA-256 recorded in the manifest is `abd6a445a7c1af86ddfa74b48038d1d39cd5dcabda2e80f1c5de33a5020b1b29`. Extracted source hashes are `BudgetContracts.cs` `0892724a4a67bf90265f7ec4369ae73fe0bd21b2b2e80052a8499d94367e1dd5`, `BudgetPorts.cs` `86de50393cd9984a68fa5d41bd429ccc16b4ecd3050931c27286869690e4b035`, and test harness `Program.cs` `082cf9fa79b0a5eae2914afcafb7807c9377c5ba7a53b4cc0e0dac9e3fe5e048`.