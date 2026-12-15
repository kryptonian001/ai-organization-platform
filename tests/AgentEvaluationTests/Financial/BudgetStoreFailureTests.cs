using Organization.Contracts.Financial;
using Organization.Infrastructure.Financial;

namespace AgentEvaluationTests.Financial;

public sealed class BudgetStoreFailureTests
{
    [Fact]
    public void ReservationPreparationAndPublicationFailuresDoNotPublishExposureOrOwnership()
    {
        foreach (var point in new[]
        {
            BudgetStoreFailurePoint.DuringAccountPreparation,
            BudgetStoreFailurePoint.BeforeAuditPreparation,
            BudgetStoreFailurePoint.BeforeReservationPublication
        })
        {
            var data = new BudgetReservationStoreTestData();
            var store = CreateFaultedStore(data, point);
            var request = data.CreateRequest();

            var failure = store.TryReserve(request);
            Assert.Equal(BudgetReservationDisposition.OperationalFailure, failure.Disposition);
            Assert.Null(failure.OwnerHandle);
            Assert.Null(store.FindByRequestId(request.Correlation.RequestId));
            var unchanged = store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
            Assert.Equal(0m, unchanged.OrganizationExposure.CurrentOutstanding);
            Assert.Equal(0m, unchanged.EmployeeExposure.CurrentOutstanding);
            Assert.DoesNotContain(unchanged.Audit, x => x.Kind == BudgetAuditEventKind.ReservationApproved);

            var retry = store.TryReserve(request);
            Assert.True(retry.Created);
            Assert.Equal(data.BoundAmount, store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period)
                .EmployeeExposure.CurrentOutstanding);
        }
    }

    [Fact]
    public void DispatchPublicationFailureRetainsConsumptionAndHoldWithoutPermission()
    {
        var data = new BudgetReservationStoreTestData();
        var store = CreateFaultedStore(data, BudgetStoreFailurePoint.BeforeDispatchPublication);
        var owner = Assert.IsType<BudgetReservationHandle>(store.TryReserve(data.CreateRequest()).OwnerHandle);
        Assert.True(store.RecordAuthorizationConsumption(owner, data.CreateConsumption(owner, store: store)));

        var result = store.AuthorizeFirstDispatch(owner);
        Assert.Equal(DispatchDisposition.OperationalFailure, result.Disposition);
        Assert.False(result.MayTransmit);
        var reservation = store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(BudgetReservationStatus.Reserved, reservation.Status);
        Assert.NotNull(reservation.AuthorizationConsumption);
        Assert.Equal(data.BoundAmount, reservation.CurrentOutstanding);
        Assert.DoesNotContain(store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period).Audit,
            x => x.Kind == BudgetAuditEventKind.DispatchAuthorized);
    }

    [Fact]
    public void FailedOverBoundSettlementLeavesAcceptedActualUnpublishedAndSuspendsSafely()
    {
        var data = new BudgetReservationStoreTestData();
        var store = CreateFaultedStore(data, BudgetStoreFailurePoint.BeforeSettlementPublication);
        var owner = BudgetSettlementStoreTests.DispatchWithStore(data, store);
        var evidence = BudgetSettlementStoreTests.CreateEvidence(data, owner,
            UsageCostStatus.Calculated, 0.0015m, "injected-over-bound-failure", store: store);

        var result = store.Settle(evidence);
        Assert.Equal(BudgetSettlementDisposition.OperationalFailure, result.Disposition);
        Assert.False(result.Settled);
        var reservation = store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(BudgetReservationStatus.Dispatched, reservation.Status);
        Assert.Null(reservation.AcceptedActual);
        Assert.Equal(data.BoundAmount, reservation.CurrentOutstanding);
        Assert.Empty(reservation.Conflicts);
        Assert.Contains(reservation.Incidents, x => x.Kind == "OperationalControlFailure");

        var snapshot = store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.Equal(0m, snapshot.EmployeeExposure.SettledAmount);
        Assert.Equal(data.BoundAmount, snapshot.EmployeeExposure.CurrentOutstanding);
        Assert.True(snapshot.OrganizationSuspended);
        Assert.True(snapshot.EmployeeSuspended);
        Assert.DoesNotContain(snapshot.Audit, x => x.Kind == BudgetAuditEventKind.ActualSettlement);
    }

    [Fact]
    public void ConflictingActualAfterFailedFirstPostingRetainsDisputeBeforeAcceptance()
    {
        var data = new BudgetReservationStoreTestData();
        var store = CreateFaultedStore(data, BudgetStoreFailurePoint.BeforeSettlementPublication);
        var owner = BudgetSettlementStoreTests.DispatchWithStore(data, store);
        var first = BudgetSettlementStoreTests.CreateEvidence(data, owner,
            UsageCostStatus.Calculated, 0.0015m, "unaccepted-over-bound-one", data.Clock.GetUtcNow().AddSeconds(-3), store);
        Assert.Equal(BudgetSettlementDisposition.OperationalFailure, store.Settle(first).Disposition);

        var competing = BudgetSettlementStoreTests.CreateEvidence(data, owner,
            UsageCostStatus.Calculated, 0.0012m, "unaccepted-over-bound-two", data.Clock.GetUtcNow().AddSeconds(-2), store);
        var conflict = store.Settle(competing);
        Assert.Equal(BudgetSettlementDisposition.ConflictingEvidence, conflict.Disposition);
        Assert.Null(conflict.AcceptedActualAmount);
        Assert.Equal(0.0015m, conflict.DisputeProtectionAmount);

        var reservation = store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(BudgetReservationStatus.Dispatched, reservation.Status);
        Assert.Null(reservation.AcceptedActual);
        Assert.Equal(2, reservation.Conflicts.Count);
        Assert.All(reservation.Conflicts, x => Assert.Null(x.AcceptedSettlement));
        Assert.Equal(0.0015m, reservation.DisputeExposure);
        var account = store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.Equal(0m, account.EmployeeExposure.SettledAmount);
        Assert.Equal(0m, account.EmployeeExposure.CurrentOutstanding);
        Assert.Equal(0.0015m, account.EmployeeExposure.DisputeExposure);
        Assert.True(account.OrganizationSuspended);
        Assert.True(account.EmployeeSuspended);

        var replay = competing with
        {
            CalculatedAtUtc = data.Clock.GetUtcNow().AddSeconds(-1),
            ActualRecord = competing.ActualRecord with { CalculatedAt = data.Clock.GetUtcNow().AddSeconds(-1) }
        };
        Assert.Equal(BudgetSettlementDisposition.IdenticalDuplicate, store.Settle(replay).Disposition);
        Assert.Equal(0.0015m, store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period)
            .EmployeeExposure.DisputeExposure);
    }

    [Fact]
    public void ConflictPreparationFailurePreservesAcceptedActualAndFailsClosed()
    {
        var data = new BudgetReservationStoreTestData();
        var store = CreateFaultedStore(data, BudgetStoreFailurePoint.DuringConflictPreparation);
        var owner = BudgetSettlementStoreTests.DispatchWithStore(data, store);
        var accepted = BudgetSettlementStoreTests.CreateEvidence(data, owner,
            UsageCostStatus.Calculated, 0.0005m, "accepted-before-conflict", data.Clock.GetUtcNow().AddSeconds(-3), store);
        Assert.Equal(BudgetSettlementDisposition.Settled, store.Settle(accepted).Disposition);

        var competitor = BudgetSettlementStoreTests.CreateEvidence(data, owner,
            UsageCostStatus.Calculated, 0.0015m, "conflict-preparation-failure", data.Clock.GetUtcNow().AddSeconds(-2), store);
        var failure = store.Settle(competitor);
        Assert.Equal(BudgetSettlementDisposition.OperationalFailure, failure.Disposition);

        var reservation = store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(BudgetReservationStatus.Settled, reservation.Status);
        Assert.Equal(0.0005m, reservation.AcceptedActual!.AuthoritativeTotal);
        Assert.Empty(reservation.Conflicts);
        Assert.Equal(0m, reservation.DisputeExposure);
        Assert.Contains(reservation.Incidents, x => x.Kind == "OperationalControlFailure");
        var account = store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.Equal(0.0005m, account.EmployeeExposure.SettledAmount);
        Assert.Equal(0m, account.EmployeeExposure.DisputeExposure);
        Assert.True(account.EmployeeSuspended);
        Assert.DoesNotContain(account.Audit, x => x.Kind == BudgetAuditEventKind.SettlementConflict);
    }

    [Fact]
    public void SnapshotConstructionFailureDoesNotMutateAuthoritativeState()
    {
        var data = new BudgetReservationStoreTestData();
        var store = CreateFaultedStore(data, BudgetStoreFailurePoint.BeforeSnapshotConstruction);
        var owner = Assert.IsType<BudgetReservationHandle>(store.TryReserve(data.CreateRequest()).OwnerHandle);

        Assert.Throws<InvalidOperationException>(() => store.FindByRequestId(owner.RequestId));
        var after = store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(BudgetReservationStatus.Reserved, after.Status);
        Assert.Equal(data.BoundAmount, after.CurrentOutstanding);
        Assert.Equal(data.BoundAmount, store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period)
            .EmployeeExposure.CurrentOutstanding);
    }

    private static InMemoryBudgetReservationStore CreateFaultedStore(BudgetReservationStoreTestData data,
        BudgetStoreFailurePoint point) => new(data.PolicyCollection, data.Clock, new HashSet<BudgetStoreFailurePoint> { point });
}
