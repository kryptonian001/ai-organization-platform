using Organization.Contracts.Financial;
using Organization.Contracts.Usage;

namespace AgentEvaluationTests.Financial;

public sealed class BudgetSettlementStoreTests
{
    [Fact]
    public void KnownZeroSettlementPostsZeroAndRemovesOriginalHoldOnlyOnce()
    {
        var data = new BudgetReservationStoreTestData();
        var owner = Dispatch(data);
        var evidence = CreateEvidence(data, owner, UsageCostStatus.KnownZero, 0m, "known-zero-evidence");

        var result = data.Store.Settle(evidence);
        Assert.Equal(BudgetSettlementDisposition.KnownZero, result.Disposition);
        Assert.True(result.Settled);
        Assert.Equal(0m, result.AcceptedActualAmount);
        Assert.Equal(0m, result.DisputeProtectionAmount);

        var duplicate = data.Store.Settle(evidence);
        Assert.Equal(BudgetSettlementDisposition.IdenticalDuplicate, duplicate.Disposition);
        Assert.Equal(BudgetReservationStatus.Settled, data.Store.FindByRequestId(owner.RequestId)!.Status);
        Assert.False(data.Store.AuthorizeFirstDispatch(owner).MayTransmit);
        Assert.Equal(BudgetOperationDisposition.InvalidState,
            data.Store.ReleaseConfirmedNoDispatch(owner, "synthetic-no-send").Disposition);
        var snapshot = data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.Equal(0m, snapshot.EmployeeExposure.SettledAmount);
        Assert.Equal(0m, snapshot.EmployeeExposure.CurrentOutstanding);
        Assert.False(snapshot.EmployeeSuspended);
    }

    [Fact]
    public void OverBoundActualIsPostedInFullAndSuspendsBothFinancialScopes()
    {
        var data = new BudgetReservationStoreTestData();
        var owner = Dispatch(data);
        var evidence = CreateEvidence(data, owner, UsageCostStatus.Calculated, 0.0015m,
            "over-bound-evidence", data.Clock.GetUtcNow().AddSeconds(-2));

        var result = data.Store.Settle(evidence);
        Assert.Equal(BudgetSettlementDisposition.OverBoundIncident, result.Disposition);
        Assert.True(result.Settled);
        Assert.Equal(0.0015m, result.AcceptedActualAmount);
        Assert.NotNull(result.IncidentId);

        var snapshot = data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.Equal(0.0015m, snapshot.OrganizationExposure.SettledAmount);
        Assert.Equal(0.0015m, snapshot.EmployeeExposure.SettledAmount);
        Assert.Equal(0m, snapshot.EmployeeExposure.CurrentOutstanding);
        Assert.True(snapshot.OrganizationSuspended);
        Assert.True(snapshot.EmployeeSuspended);
        Assert.Single(snapshot.Incidents);

        var replay = evidence with
        {
            CalculatedAtUtc = data.Clock.GetUtcNow().AddSeconds(-1),
            ActualRecord = evidence.ActualRecord with { CalculatedAt = data.Clock.GetUtcNow().AddSeconds(-1) }
        };
        var duplicate = data.Store.Settle(replay);
        Assert.Equal(BudgetSettlementDisposition.IdenticalDuplicate, duplicate.Disposition);
        var afterReplay = data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.Equal(0.0015m, afterReplay.EmployeeExposure.SettledAmount);
        Assert.Single(afterReplay.Incidents);
    }

    [Fact]
    public void SettlementConflictPreservesAcceptedActualAndAddsDeduplicatedDisputeProtection()
    {
        var data = new BudgetReservationStoreTestData();
        var owner = Dispatch(data);
        var accepted = CreateEvidence(data, owner, UsageCostStatus.Calculated, 0.0005m,
            "accepted-evidence", data.Clock.GetUtcNow().AddSeconds(-3));
        Assert.Equal(BudgetSettlementDisposition.Settled, data.Store.Settle(accepted).Disposition);

        var competing = CreateEvidence(data, owner, UsageCostStatus.Calculated, 0.0015m,
            "competing-evidence", data.Clock.GetUtcNow().AddSeconds(-2));
        var conflict = data.Store.Settle(competing);
        Assert.Equal(BudgetSettlementDisposition.ConflictingEvidence, conflict.Disposition);
        Assert.Equal(0.0005m, conflict.AcceptedActualAmount);
        Assert.Equal(0.0015m, conflict.DisputeProtectionAmount);
        Assert.NotNull(conflict.IncidentId);

        var lowerCompetitor = CreateEvidence(data, owner, UsageCostStatus.Calculated, 0.0012m,
            "lower-competing-evidence", data.Clock.GetUtcNow().AddSeconds(-1));
        var lowerConflict = data.Store.Settle(lowerCompetitor);
        Assert.Equal(BudgetSettlementDisposition.ConflictingEvidence, lowerConflict.Disposition);
        Assert.Equal(0.0015m, lowerConflict.DisputeProtectionAmount);

        var replay = competing with
        {
            CalculatedAtUtc = data.Clock.GetUtcNow().AddSeconds(-1),
            ActualRecord = competing.ActualRecord with { CalculatedAt = data.Clock.GetUtcNow().AddSeconds(-1) }
        };
        Assert.Equal(BudgetSettlementDisposition.EquivalentConflictReplay, data.Store.Settle(replay).Disposition);

        var snapshot = data.Store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(BudgetReservationStatus.Settled, snapshot.Status);
        Assert.Equal(0.0005m, snapshot.AcceptedActual!.AuthoritativeTotal);
        Assert.Equal(0m, snapshot.CurrentOutstanding);
        Assert.Equal(0.0015m, snapshot.DisputeExposure);
        Assert.Equal(2, snapshot.Conflicts.Count);
        var account = data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.Equal(0.0005m, account.EmployeeExposure.SettledAmount);
        Assert.Equal(0.0015m, account.EmployeeExposure.DisputeExposure);
        Assert.True(account.OrganizationSuspended);
        Assert.True(account.EmployeeSuspended);
    }

    [Fact]
    public void SettlementReplayWithMismatchedOriginalUsageIsRejectedWithoutConflict()
    {
        var data = new BudgetReservationStoreTestData();
        var owner = Dispatch(data);
        var accepted = CreateEvidence(data, owner, UsageCostStatus.Calculated, 0.0005m, "accepted-correlation");
        Assert.Equal(BudgetSettlementDisposition.Settled, data.Store.Settle(accepted).Disposition);
        Assert.Equal(BudgetSettlementDisposition.Rejected,
            data.Store.Settle(accepted with { AuthoritativeTotal = 0.001m }).Disposition);

        var mismatched = accepted with
        {
            OriginalUsageRecord = accepted.OriginalUsageRecord with { EmployeeIdentity = "employee-2" }
        };
        var result = data.Store.Settle(mismatched);

        Assert.Equal(BudgetSettlementDisposition.Rejected, result.Disposition);
        var snapshot = data.Store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(0.0005m, snapshot.AcceptedActual!.AuthoritativeTotal);
        Assert.Empty(snapshot.Conflicts);
        Assert.Empty(snapshot.Incidents);
        Assert.False(data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period).EmployeeSuspended);
    }

    [Fact]
    public void EstimatedUsageRemainsUnresolvedAndKeepsTheFullBound()
    {
        var data = new BudgetReservationStoreTestData();
        var owner = Dispatch(data);
        var evidence = CreateEvidence(data, owner, UsageCostStatus.Estimated, 0.001m,
            "estimated-not-authoritative");

        var result = data.Store.Settle(evidence);
        Assert.Equal(BudgetSettlementDisposition.Unresolved, result.Disposition);
        Assert.False(result.Settled);
        var snapshot = data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.Equal(BudgetReservationStatus.Unresolved, snapshot.Reservations.Single().Status);
        Assert.Equal(data.BoundAmount, snapshot.EmployeeExposure.CurrentOutstanding);
        Assert.Equal(0m, snapshot.EmployeeExposure.SettledAmount);
        Assert.Equal(BudgetOperationDisposition.InvalidState,
            data.Store.ReleaseConfirmedNoDispatch(owner, "synthetic-no-send").Disposition);
        Assert.False(data.Store.AuthorizeFirstDispatch(owner).MayTransmit);
    }

    [Fact]
    public void MissingCurrentMonthPolicyDeniesAdmissionButAllowsExistingSettlement()
    {
        var data = new BudgetReservationStoreTestData();
        var owner = Dispatch(data);
        data.Clock.SetUtcNow(new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero));

        var rejected = data.Store.TryReserve(data.CreateRequest());
        Assert.Equal(BudgetReservationDisposition.MissingPolicy, rejected.Disposition);
        Assert.Null(rejected.OwnerHandle);

        var evidence = CreateEvidence(data, owner, UsageCostStatus.Calculated, 0.0005m,
            "settle-without-next-month-policy", data.Clock.GetUtcNow().AddSeconds(-1));
        Assert.Equal(BudgetSettlementDisposition.Settled, data.Store.Settle(evidence).Disposition);
        var reservation = data.Store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(BudgetReservationStatus.Settled, reservation.Status);
        Assert.Equal(0m, reservation.CurrentOutstanding);
        Assert.Equal(0m, reservation.PriorPeriodCarry);
    }

    [Fact]
    public async Task ConcurrentDuplicateSettlementPostsActualExactlyOnce()
    {
        var data = new BudgetReservationStoreTestData();
        var owner = Dispatch(data);
        var evidence = CreateEvidence(data, owner, UsageCostStatus.Calculated, 0.0005m, "duplicate-settlement-race");
        const int contenders = 8;
        using var ready = new CountdownEvent(contenders);
        using var start = new ManualResetEventSlim();
        var tasks = Enumerable.Range(0, contenders).Select(_ => Task.Run(() =>
        {
            ready.Signal();
            start.Wait(TestContext.Current.CancellationToken);
            return data.Store.Settle(evidence);
        }, TestContext.Current.CancellationToken)).ToArray();

        Assert.True(ready.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        start.Set();
        var results = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Single(results, x => x.Disposition == BudgetSettlementDisposition.Settled);
        Assert.Equal(contenders - 1, results.Count(x => x.Disposition == BudgetSettlementDisposition.IdenticalDuplicate));
        var account = data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.Equal(0.0005m, account.EmployeeExposure.SettledAmount);
        Assert.Equal(0m, account.EmployeeExposure.CurrentOutstanding);
    }

    [Fact]
    public async Task ConcurrentSettlementAndConflictPreserveOneAcceptedActualAndOneDispute()
    {
        var data = new BudgetReservationStoreTestData();
        var owner = Dispatch(data);
        var lower = CreateEvidence(data, owner, UsageCostStatus.Calculated, 0.0005m,
            "settlement-race-lower", data.Clock.GetUtcNow().AddSeconds(-3));
        var higher = CreateEvidence(data, owner, UsageCostStatus.Calculated, 0.0015m,
            "settlement-race-higher", data.Clock.GetUtcNow().AddSeconds(-2));
        using var ready = new CountdownEvent(2);
        using var start = new ManualResetEventSlim();
        var tasks = new[] { lower, higher }.Select(evidence => Task.Run(() =>
        {
            ready.Signal();
            start.Wait(TestContext.Current.CancellationToken);
            return data.Store.Settle(evidence);
        }, TestContext.Current.CancellationToken)).ToArray();

        Assert.True(ready.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        start.Set();
        var results = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Single(results, x => x.Disposition is BudgetSettlementDisposition.Settled or BudgetSettlementDisposition.OverBoundIncident);
        Assert.Single(results, x => x.Disposition == BudgetSettlementDisposition.ConflictingEvidence);

        var reservation = data.Store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(BudgetReservationStatus.Settled, reservation.Status);
        Assert.Contains(reservation.AcceptedActual!.AuthoritativeTotal, new[] { 0.0005m, 0.0015m });
        Assert.Single(reservation.Conflicts);
        Assert.True(reservation.DisputeExposure >= data.BoundAmount);
        var account = data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.Equal(reservation.AcceptedActual.AuthoritativeTotal, account.EmployeeExposure.SettledAmount);
        Assert.Equal(reservation.DisputeExposure, account.EmployeeExposure.DisputeExposure);
        Assert.True(account.OrganizationSuspended);
        Assert.True(account.EmployeeSuspended);
    }

    [Fact]
    public async Task RolloverAdmissionRacingLateSettlementPreservesBothAccountInvariants()
    {
        var data = new BudgetReservationStoreTestData(includeAprilPolicy: true);
        var oldOwner = Dispatch(data);
        data.Clock.SetUtcNow(new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero));
        var evidence = CreateEvidence(data, oldOwner, UsageCostStatus.Calculated, 0.0005m,
            "late-settlement-race", data.Clock.GetUtcNow().AddSeconds(-1));
        var aprilRequest = data.CreateRequest();
        using var ready = new CountdownEvent(2);
        using var start = new ManualResetEventSlim();
        var settlementTask = Task.Run(() =>
        {
            ready.Signal();
            start.Wait(TestContext.Current.CancellationToken);
            return data.Store.Settle(evidence);
        }, TestContext.Current.CancellationToken);
        var admissionTask = Task.Run(() =>
        {
            ready.Signal();
            start.Wait(TestContext.Current.CancellationToken);
            return data.Store.TryReserve(aprilRequest);
        }, TestContext.Current.CancellationToken);

        Assert.True(ready.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        start.Set();
        var settlement = await settlementTask.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        var admission = await admissionTask.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(BudgetSettlementDisposition.Settled, settlement.Disposition);
        Assert.True(admission.Created);

        var april = data.Store.GetSnapshot("org-1", "employee-1", new BudgetPeriod(2026, 4));
        Assert.Equal(data.BoundAmount, april.EmployeeExposure.CurrentOutstanding);
        Assert.Equal(0m, april.EmployeeExposure.PriorPeriodCarry);
        Assert.Equal(0m, april.EmployeeExposure.SettledAmount);
        Assert.Equal(0.001m, april.EmployeeAvailable);
        var march = data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.Equal(0.0005m, march.EmployeeExposure.SettledAmount);
        Assert.Equal(BudgetReservationStoreTestData.Period,
            data.Store.FindByRequestId(oldOwner.RequestId)!.OriginalPeriod);
    }

    internal static BudgetReservationHandle Dispatch(BudgetReservationStoreTestData data) =>
        DispatchWithStore(data, data.Store);

    internal static BudgetReservationHandle DispatchWithStore(BudgetReservationStoreTestData data,
        Organization.Application.Interfaces.Financial.IBudgetReservationStore store,
        BudgetReservationRequest? request = null)
    {
        var admissionRequest = request ?? data.CreateRequest();
        var owner = Assert.IsType<BudgetReservationHandle>(store.TryReserve(admissionRequest).OwnerHandle);
        data.Clock.Advance(TimeSpan.FromSeconds(10));
        var consumedAt = data.Clock.GetUtcNow().AddSeconds(-9);
        var consumed = store.RecordAuthorizationConsumption(owner,
            data.CreateConsumption(owner, consumed: consumedAt, store: store));
        Assert.True(consumed, string.Join(" | ", store.GetSnapshot("org-1", "employee-1",
            BudgetReservationStoreTestData.Period).Audit.Select(x => x.ReasonOrDisposition)));
        Assert.True(store.AuthorizeFirstDispatch(owner).MayTransmit);
        return owner;
    }

    internal static BudgetSettlementEvidence CreateEvidence(BudgetReservationStoreTestData data,
        BudgetReservationHandle owner, UsageCostStatus status, decimal amount, string evidenceReference,
        DateTimeOffset? calculatedAt = null,
        Organization.Application.Interfaces.Financial.IBudgetReservationStore? store = null)
    {
        var reservation = (store ?? data.Store).FindByRequestId(owner.RequestId)!;
        var correlation = reservation.Correlation;
        var calculated = calculatedAt ?? data.Clock.GetUtcNow().AddSeconds(-1);
        var requestAt = correlation.RequestOccurredAtUtc;
        var completedAt = correlation.AdmittedAtUtc.AddSeconds(2);
        var source = BillingEvidenceSource.MicrosoftExtensionsAi;
        var billing = new BillingMetadataEvidence(
            new(10, BillingEvidenceStatus.Available, source),
            new(5, BillingEvidenceStatus.Available, source),
            new(15, BillingEvidenceStatus.Available, source),
            new(0, BillingEvidenceStatus.Available, source),
            new(0, BillingEvidenceStatus.Available, BillingEvidenceSource.VerifiedRawProviderResponse),
            null, BillingEvidenceStatus.Available, BillingEvidenceStatus.Available,
            true, true, true, source);
        var usage = new TokenUsageRecord(correlation.RequestId, correlation.ExecutionId,
            correlation.AssignmentId, correlation.RegisteredAgentKey, correlation.Provider,
            correlation.RequestedModel, correlation.RequestedModel, 10, 5, 15, 0,
            requestAt, completedAt, completedAt - requestAt, UsageExecutionStatus.Completed,
            null, false, correlation.RequestedProcessingTier, correlation.RequestedProcessingTier,
            "synthetic-provider-request", "synthetic-provider-completion", null, 0, billing,
            correlation.EmployeeId, "Global", "USD", correlation.OrganizationId);
        var pricingId = Guid.NewGuid();
        var record = new UsageCostRecord(correlation.RequestId, correlation.ExecutionId,
            correlation.AssignmentId, correlation.RegisteredAgentKey, correlation.Provider,
            correlation.RequestedModel, pricingId, "USD", amount, 0m, 0m, amount, status,
            null, calculated, correlation.RequestedProcessingTier, correlation.RequestedProcessingTier,
            correlation.RequestedProcessingTier, correlation.RequestedModel,
            correlation.OrganizationId, correlation.EmployeeId, "Global", "SyntheticText",
            "synthetic-provider-request", "synthetic-provider-completion", requestAt, 0m, billing);
        return new BudgetSettlementEvidence(owner.ReservationId, owner.RequestId, usage, record,
            pricingId.ToString("D"), status.ToString(), "USD", amount, calculated,
            evidenceReference, "Synthetic store-boundary evidence only.");
    }

    [Fact]
    public void QualifyingLateSettlementSurvivesFinancialClockRollback()
    {
        var data = new BudgetReservationStoreTestData(includeAprilPolicy: true);
        var owner = Dispatch(data);
        var aprilBoundary = new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero);
        data.Clock.SetUtcNow(aprilBoundary);
        var evidence = CreateEvidence(data, owner, UsageCostStatus.Calculated, 0.0005m,
            "late-settlement-at-april-boundary", aprilBoundary.AddTicks(-1));

        var accepted = data.Store.Settle(evidence);
        Assert.Equal(BudgetSettlementDisposition.Settled, accepted.Disposition);
        data.Clock.SetUtcNow(aprilBoundary.AddTicks(-1));
        var replay = data.Store.Settle(evidence);

        Assert.Equal(BudgetSettlementDisposition.IdenticalDuplicate, replay.Disposition);
        Assert.True(replay.Settled);
        Assert.Equal(0.0005m, replay.AcceptedActualAmount);
        var march = data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.Equal(aprilBoundary.AddTicks(-1), march.WallClockObservedAtUtc);
        Assert.Equal(aprilBoundary, march.FinancialTimeWatermarkUtc);
        Assert.Equal(0.0005m, march.EmployeeExposure.SettledAmount);
        Assert.Equal(0m, march.EmployeeExposure.CurrentOutstanding);
        var denied = data.Store.TryReserve(data.CreateRequest(at: data.Clock.GetUtcNow()));
        Assert.Equal(BudgetReservationDisposition.OperationalFailure, denied.Disposition);
        Assert.Null(denied.OwnerHandle);
    }

    [Theory]
    [InlineData("requested-match")]
    [InlineData("requested-mismatch")]
    [InlineData("required-region-missing")]
    [InlineData("usage-actual-region-mismatch")]
    [InlineData("calculated-before-completion")]
    [InlineData("calculated-at-completion")]
    [InlineData("future-calculation")]
    [InlineData("completion-before-start")]
    public void SettlementRegionAndChronologyAreCorrelated(string testCase)
    {
        var data = new BudgetReservationStoreTestData();
        var requestedRegion = testCase is "requested-match" or "requested-mismatch" or "required-region-missing"
            ? "west" : null;
        var request = data.CreateRequest(requestedRegion: requestedRegion);
        var owner = DispatchWithStore(data, data.Store, request);
        var evidence = CreateEvidence(data, owner, UsageCostStatus.Calculated, 0.0005m, "region-chronology-test");
        switch (testCase)
        {
            case "requested-match":
                evidence = evidence with
                {
                    OriginalUsageRecord = evidence.OriginalUsageRecord with { PricingRegion = "west" },
                    ActualRecord = evidence.ActualRecord with { PricingRegion = "west" }
                };
                break;
            case "requested-mismatch": break;
            case "required-region-missing":
                evidence = evidence with
                {
                    OriginalUsageRecord = evidence.OriginalUsageRecord with { PricingRegion = null },
                    ActualRecord = evidence.ActualRecord with { PricingRegion = null }
                };
                break;
            case "usage-actual-region-mismatch":
                evidence = evidence with { ActualRecord = evidence.ActualRecord with { PricingRegion = "west" } };
                break;
            case "calculated-before-completion":
                var beforeCompletion = evidence.OriginalUsageRecord.CompletedAt.AddTicks(-1);
                evidence = evidence with
                {
                    CalculatedAtUtc = beforeCompletion,
                    ActualRecord = evidence.ActualRecord with { CalculatedAt = beforeCompletion }
                };
                break;
            case "calculated-at-completion":
                var atCompletion = evidence.OriginalUsageRecord.CompletedAt;
                evidence = evidence with
                {
                    CalculatedAtUtc = atCompletion,
                    ActualRecord = evidence.ActualRecord with { CalculatedAt = atCompletion }
                };
                break;
            case "future-calculation":
                var future = data.Clock.GetUtcNow().AddTicks(1);
                evidence = evidence with
                {
                    CalculatedAtUtc = future,
                    ActualRecord = evidence.ActualRecord with { CalculatedAt = future }
                };
                break;
            case "completion-before-start":
                evidence = evidence with
                {
                    OriginalUsageRecord = evidence.OriginalUsageRecord with
                    {
                        CompletedAt = evidence.OriginalUsageRecord.StartedAt.AddTicks(-1),
                        Duration = TimeSpan.FromTicks(-1)
                    }
                };
                break;
            default: throw new ArgumentOutOfRangeException(nameof(testCase));
        }

        var result = data.Store.Settle(evidence);
        var accepts = testCase is "requested-match" or "calculated-at-completion";
        Assert.Equal(accepts ? BudgetSettlementDisposition.Settled : BudgetSettlementDisposition.Rejected,
            result.Disposition);
        Assert.Equal(accepts ? 0m : data.BoundAmount,
            data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period)
                .EmployeeExposure.CurrentOutstanding);
    }

    [Fact]
    public void ConflictReplayIsNotSettlementSuccessAndDoesNotMutateExposureAgain()
    {
        var data = new BudgetReservationStoreTestData();
        var owner = Dispatch(data);
        var accepted = CreateEvidence(data, owner, UsageCostStatus.Calculated, 0.0005m, "audit-accepted");
        Assert.Equal(BudgetSettlementDisposition.Settled, data.Store.Settle(accepted).Disposition);
        var conflict = CreateEvidence(data, owner, UsageCostStatus.Calculated, 0.0015m, "audit-conflict");
        Assert.Equal(BudgetSettlementDisposition.ConflictingEvidence, data.Store.Settle(conflict).Disposition);

        var replay = data.Store.Settle(conflict);
        var incompleteResult = new BudgetSettlementResult(BudgetSettlementDisposition.IdenticalDuplicate,
            owner.RequestId, owner.ReservationId, null, 0m, null, "invalid accepted replay shape");
        var account = data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);

        Assert.Equal(BudgetSettlementDisposition.EquivalentConflictReplay, replay.Disposition);
        Assert.False(replay.Settled);
        Assert.Equal(0.0005m, replay.AcceptedActualAmount);
        Assert.False(incompleteResult.Settled);
        Assert.Equal(0.0005m, account.EmployeeExposure.SettledAmount);
        Assert.Equal(0.0015m, account.EmployeeExposure.DisputeExposure);
        Assert.Contains(account.Audit, x => x.Kind == BudgetAuditEventKind.DuplicateOperation &&
            x.ReasonOrDisposition == "equivalent-conflict-replay" && x.PreviousState == x.ResultingState);
        Assert.All(account.Audit, audit => audit.EnsureValid());
    }
}
