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
            BudgetStoreFailurePoint.DuringReservationAccountPreparation,
            BudgetStoreFailurePoint.BeforeAuditPreparation,
            BudgetStoreFailurePoint.BeforeReservationAuditPreparation,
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
    public void ConsumptionAuditPreparationFailureDoesNotCommitConsumption()
    {
        var data = new BudgetReservationStoreTestData();
        var store = CreateFaultedStore(data, BudgetStoreFailurePoint.BeforeConsumptionAuditPreparation);
        var owner = Assert.IsType<BudgetReservationHandle>(store.TryReserve(data.CreateRequest()).OwnerHandle);

        Assert.False(store.RecordAuthorizationConsumption(owner, data.CreateConsumption(owner, store: store)));
        Assert.Null(store.FindByRequestId(owner.RequestId)!.AuthorizationConsumption);
        Assert.Equal(data.BoundAmount, store.FindByRequestId(owner.RequestId)!.CurrentOutstanding);
        Assert.True(store.RecordAuthorizationConsumption(owner, data.CreateConsumption(owner, store: store)));
    }

    [Fact]
    public void DispatchAuditPreparationFailureDoesNotCommitDispatch()
    {
        var data = new BudgetReservationStoreTestData();
        var store = CreateFaultedStore(data, BudgetStoreFailurePoint.BeforeDispatchAuditPreparation);
        var owner = Assert.IsType<BudgetReservationHandle>(store.TryReserve(data.CreateRequest()).OwnerHandle);
        Assert.True(store.RecordAuthorizationConsumption(owner, data.CreateConsumption(owner, store: store)));

        var failed = store.AuthorizeFirstDispatch(owner);
        Assert.Equal(DispatchDisposition.OperationalFailure, failed.Disposition);
        Assert.False(failed.MayTransmit);
        var retained = store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(BudgetReservationStatus.Reserved, retained.Status);
        Assert.Null(retained.DispatchAuthorizedAtUtc);
        Assert.DoesNotContain(store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period).Audit,
            x => x.Kind == BudgetAuditEventKind.DispatchAuthorized);
        Assert.True(store.AuthorizeFirstDispatch(owner).MayTransmit);
    }

    [Theory]
    [InlineData(nameof(BudgetStoreFailurePoint.BeforeReleasePreparation))]
    [InlineData(nameof(BudgetStoreFailurePoint.BeforeReleaseAuditPreparation))]
    public void ReleasePreparationAndAuditFailureWindowsKeepReservationAtomic(string failurePoint)
    {
        var data = new BudgetReservationStoreTestData();
        var store = CreateFaultedStore(data, Enum.Parse<BudgetStoreFailurePoint>(failurePoint));
        var owner = Assert.IsType<BudgetReservationHandle>(store.TryReserve(data.CreateRequest()).OwnerHandle);

        var failed = store.ReleaseConfirmedNoDispatch(owner, "synthetic-no-send");
        Assert.Equal(BudgetOperationDisposition.OperationalFailure, failed.Disposition);
        var retained = store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(BudgetReservationStatus.Reserved, retained.Status);
        Assert.Equal(data.BoundAmount, retained.CurrentOutstanding);
        Assert.DoesNotContain(store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period).Audit,
            x => x.Kind == BudgetAuditEventKind.ConfirmedPreDispatchRelease);
        Assert.Equal(BudgetOperationDisposition.Succeeded,
            store.ReleaseConfirmedNoDispatch(owner, "synthetic-no-send").Disposition);
    }

    [Fact]
    public void UnresolvedAuditPreparationFailureDoesNotCommitLifecycleTransition()
    {
        var data = new BudgetReservationStoreTestData();
        var store = CreateFaultedStore(data, BudgetStoreFailurePoint.BeforeUnresolvedAuditPreparation);
        var owner = BudgetSettlementStoreTests.DispatchWithStore(data, store);

        var failed = store.MarkUnresolved(owner.RequestId, "synthetic-unknown-usage");
        Assert.Equal(BudgetOperationDisposition.OperationalFailure, failed.Disposition);
        var retained = store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(BudgetReservationStatus.Dispatched, retained.Status);
        Assert.Equal(data.BoundAmount, retained.CurrentOutstanding);
        Assert.Equal(BudgetOperationDisposition.Succeeded,
            store.MarkUnresolved(owner.RequestId, "synthetic-unknown-usage").Disposition);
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
        Assert.Null(reservation.DispatchAuthorizedAtUtc);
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
        Assert.Contains(reservation.UnacceptedSettlementEvidence, x => x.ActualRecord.IsFinanciallyEquivalentTo(evidence.ActualRecord));
        Assert.Contains(reservation.Incidents, x => x.Kind == "OperationalControlFailure");

        var snapshot = store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.Equal(0m, snapshot.EmployeeExposure.SettledAmount);
        Assert.Equal(data.BoundAmount, snapshot.EmployeeExposure.CurrentOutstanding);
        Assert.True(snapshot.OrganizationSuspended);
        Assert.True(snapshot.EmployeeSuspended);
        Assert.DoesNotContain(snapshot.Audit, x => x.Kind == BudgetAuditEventKind.ActualSettlement);
    }

    [Fact]
    public void FailedInBoundSettlementRetainsCandidateUntilSuccessfulRetry()
    {
        var data = new BudgetReservationStoreTestData();
        var store = CreateFaultedStore(data, BudgetStoreFailurePoint.BeforeSettlementPublication);
        var owner = BudgetSettlementStoreTests.DispatchWithStore(data, store);
        var evidence = BudgetSettlementStoreTests.CreateEvidence(data, owner,
            UsageCostStatus.Calculated, 0.0005m, "in-bound-publication-failure", store: store);

        var failed = store.Settle(evidence);

        Assert.Equal(BudgetSettlementDisposition.OperationalFailure, failed.Disposition);
        Assert.False(failed.Settled);
        var pending = store.FindByRequestId(owner.RequestId)!;
        Assert.Null(pending.AcceptedActual);
        Assert.Single(pending.UnacceptedSettlementEvidence);
        Assert.True(pending.UnacceptedSettlementEvidence[0].ActualRecord.IsFinanciallyEquivalentTo(evidence.ActualRecord));
        Assert.Equal(data.BoundAmount, pending.CurrentOutstanding);
        Assert.Contains(pending.Incidents, x => x.Kind == "OperationalControlFailure");

        var retried = store.Settle(evidence);
        Assert.Equal(BudgetSettlementDisposition.Settled, retried.Disposition);
        var committed = store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(0.0005m, committed.AcceptedActual!.AuthoritativeTotal);
        Assert.Empty(committed.UnacceptedSettlementEvidence);
        Assert.Equal(0.0005m, store.GetSnapshot("org-1", "employee-1",
            BudgetReservationStoreTestData.Period).EmployeeExposure.SettledAmount);
    }

    [Theory]
    [InlineData(nameof(BudgetStoreFailurePoint.DuringSettlementPreparation))]
    [InlineData(nameof(BudgetStoreFailurePoint.BeforeSettlementAuditPreparation))]
    public void SettlementPreparationAndAuditFailuresRetainCandidateAndAllowRetry(string failurePoint)
    {
        var data = new BudgetReservationStoreTestData();
        var store = CreateFaultedStore(data, Enum.Parse<BudgetStoreFailurePoint>(failurePoint));
        var owner = BudgetSettlementStoreTests.DispatchWithStore(data, store);
        var evidence = BudgetSettlementStoreTests.CreateEvidence(data, owner,
            UsageCostStatus.Calculated, 0.0005m, $"settlement-failure-{failurePoint}", store: store);

        var failed = store.Settle(evidence);

        Assert.Equal(BudgetSettlementDisposition.OperationalFailure, failed.Disposition);
        var retained = store.FindByRequestId(owner.RequestId)!;
        Assert.Null(retained.AcceptedActual);
        Assert.Equal(BudgetReservationStatus.Dispatched, retained.Status);
        Assert.Equal(data.BoundAmount, retained.CurrentOutstanding);
        Assert.Contains(retained.UnacceptedSettlementEvidence,
            x => x.ActualRecord.IsFinanciallyEquivalentTo(evidence.ActualRecord));
        Assert.DoesNotContain(store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period).Audit,
            x => x.Kind == BudgetAuditEventKind.ActualSettlement);

        Assert.Equal(BudgetSettlementDisposition.Settled, store.Settle(evidence).Disposition);
        Assert.Equal(0.0005m, store.FindByRequestId(owner.RequestId)!.AcceptedActual!.AuthoritativeTotal);
    }

    [Theory]
    [InlineData(nameof(BudgetStoreFailurePoint.BeforeConflictAuditPreparation))]
    [InlineData(nameof(BudgetStoreFailurePoint.BeforeConflictPublication))]
    public void ConflictAuditAndPublicationFailuresRetainAcceptedActualAndRetryEvidence(string failurePoint)
    {
        var data = new BudgetReservationStoreTestData();
        var store = CreateFaultedStore(data, Enum.Parse<BudgetStoreFailurePoint>(failurePoint));
        var owner = BudgetSettlementStoreTests.DispatchWithStore(data, store);
        var accepted = BudgetSettlementStoreTests.CreateEvidence(data, owner,
            UsageCostStatus.Calculated, 0.0005m, "accepted-before-conflict-window", store: store);
        Assert.Equal(BudgetSettlementDisposition.Settled, store.Settle(accepted).Disposition);
        var competitor = BudgetSettlementStoreTests.CreateEvidence(data, owner,
            UsageCostStatus.Calculated, 0.0015m, $"conflict-window-{failurePoint}", store: store);

        var failed = store.Settle(competitor);

        Assert.Equal(BudgetSettlementDisposition.OperationalFailure, failed.Disposition);
        var retained = store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(0.0005m, retained.AcceptedActual!.AuthoritativeTotal);
        Assert.Empty(retained.Conflicts);
        Assert.Contains(retained.UnacceptedSettlementEvidence,
            x => x.ActualRecord.IsFinanciallyEquivalentTo(competitor.ActualRecord));
        Assert.DoesNotContain(store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period).Audit,
            x => x.Kind == BudgetAuditEventKind.SettlementConflict);

        Assert.Equal(BudgetSettlementDisposition.ConflictingEvidence, store.Settle(competitor).Disposition);
        var committed = store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(0.0005m, committed.AcceptedActual!.AuthoritativeTotal);
        Assert.Single(committed.Conflicts);
        Assert.Empty(committed.UnacceptedSettlementEvidence);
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
        Assert.Equal(BudgetSettlementDisposition.EquivalentConflictReplay, store.Settle(replay).Disposition);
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
        Assert.Contains(reservation.UnacceptedSettlementEvidence, x => x.ActualRecord.IsFinanciallyEquivalentTo(competitor.ActualRecord));
        Assert.Contains(reservation.Incidents, x => x.Kind == "OperationalControlFailure");
        var account = store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.Equal(0.0005m, account.EmployeeExposure.SettledAmount);
        Assert.Equal(0m, account.EmployeeExposure.DisputeExposure);
        Assert.True(account.EmployeeSuspended);
        Assert.DoesNotContain(account.Audit, x => x.Kind == BudgetAuditEventKind.SettlementConflict);
        Assert.Contains(reservation.UnacceptedSettlementEvidence, x =>
            x.ActualRecord.IsFinanciallyEquivalentTo(competitor.ActualRecord));

        var retry = store.Settle(competitor);
        Assert.Equal(BudgetSettlementDisposition.ConflictingEvidence, retry.Disposition);
        var afterRetry = store.FindByRequestId(owner.RequestId)!;
        Assert.Single(afterRetry.Conflicts);
        Assert.Empty(afterRetry.UnacceptedSettlementEvidence);
        Assert.Equal(0.0005m, afterRetry.AcceptedActual!.AuthoritativeTotal);
        Assert.Equal(0.0015m, afterRetry.DisputeExposure);
        Assert.Equal(BudgetSettlementDisposition.EquivalentConflictReplay, store.Settle(competitor).Disposition);
        Assert.Single(store.FindByRequestId(owner.RequestId)!.Conflicts);
    }

    [Theory]
    [InlineData(nameof(BudgetStoreFailurePoint.BeforeCriticalProtectionPreparation))]
    [InlineData(nameof(BudgetStoreFailurePoint.BeforeCriticalProtectionPublication))]
    public void CriticalProtectionFailureStillRetainsCandidateAndLatchesFailClosed(string failurePoint)
    {
        var point = Enum.Parse<BudgetStoreFailurePoint>(failurePoint);
        var data = new BudgetReservationStoreTestData();
        var store = new InMemoryBudgetReservationStore(data.PolicyCollection, data.Clock,
            new HashSet<BudgetStoreFailurePoint> { BudgetStoreFailurePoint.BeforeSettlementPublication, point });
        var owner = BudgetSettlementStoreTests.DispatchWithStore(data, store);
        var evidence = BudgetSettlementStoreTests.CreateEvidence(data, owner,
            UsageCostStatus.Calculated, 0.0015m, $"protection-{point}", store: store);

        var failed = store.Settle(evidence);

        Assert.Equal(BudgetSettlementDisposition.OperationalFailure, failed.Disposition);
        Assert.False(failed.Settled);
        var reservation = store.FindByRequestId(owner.RequestId)!;
        Assert.Null(reservation.AcceptedActual);
        Assert.Single(reservation.UnacceptedSettlementEvidence);
        Assert.True(reservation.UnacceptedSettlementEvidence[0].ActualRecord.IsFinanciallyEquivalentTo(evidence.ActualRecord));
        Assert.Contains(reservation.Incidents, x => x.Kind == "OperationalControlFailure");
        var snapshot = store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.True(snapshot.FailClosed);
        Assert.True(snapshot.OrganizationSuspended);
        Assert.True(snapshot.EmployeeSuspended);
        Assert.Equal(data.BoundAmount, snapshot.EmployeeExposure.CurrentOutstanding);
        Assert.Contains(snapshot.Audit, x => x.Kind == BudgetAuditEventKind.FinancialIncident &&
            x.ReasonOrDisposition == "OperationalControlFailure");
        Assert.Contains(snapshot.Audit, x => x.Kind == BudgetAuditEventKind.SpendingSuspended);
        Assert.All(snapshot.Audit, audit => audit.EnsureValid());

        var retry = store.Settle(evidence);
        Assert.Equal(BudgetSettlementDisposition.OverBoundIncident, retry.Disposition);
        var accepted = store.FindByRequestId(owner.RequestId)!;
        Assert.NotNull(accepted.AcceptedActual);
        Assert.Empty(accepted.UnacceptedSettlementEvidence);
        Assert.Equal(0.0015m, store.GetSnapshot("org-1", "employee-1",
            BudgetReservationStoreTestData.Period).EmployeeExposure.SettledAmount);
        Assert.Equal(BudgetSettlementDisposition.IdenticalDuplicate, store.Settle(evidence).Disposition);
        var afterRetry = store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.True(afterRetry.FailClosed);
        Assert.True(afterRetry.OrganizationSuspended);
        Assert.True(afterRetry.EmployeeSuspended);
    }

    [Fact]
    public void OwnerCapabilityNeverAppearsInEvidenceOrAuditReferences()
    {
        var data = new BudgetReservationStoreTestData();
        var store = data.Store;
        var owner = Assert.IsType<BudgetReservationHandle>(store.TryReserve(data.CreateRequest()).OwnerHandle);
        var leakedReference = $"owner-{owner.OwnerToken:N}";
        var guidReferences = new[] { "N", "D", "B", "P", "X" }
            .Select(format => owner.OwnerToken.ToString(format));
        Assert.All(guidReferences, reference => Assert.Equal(BudgetOperationDisposition.Rejected,
            store.ReleaseConfirmedNoDispatch(owner, reference).Disposition));
        var release = store.ReleaseConfirmedNoDispatch(owner, leakedReference);
        Assert.Equal(BudgetOperationDisposition.Rejected, release.Disposition);
        Assert.Equal(BudgetReservationStatus.Reserved, store.FindByRequestId(owner.RequestId)!.Status);

        Assert.True(store.RecordAuthorizationConsumption(owner, data.CreateConsumption(owner)));
        Assert.True(store.AuthorizeFirstDispatch(owner).MayTransmit);
        data.Clock.Advance(TimeSpan.FromSeconds(5));
        foreach (var reference in new[] { "N", "D", "B", "P", "X" }
                     .Select(format => owner.OwnerToken.ToString(format)))
        {
            var tokenSettlement = BudgetSettlementStoreTests.CreateEvidence(data, owner,
                UsageCostStatus.Calculated, 0.0005m, reference);
            Assert.Equal(BudgetSettlementDisposition.Rejected, store.Settle(tokenSettlement).Disposition);
        }
        var unsafeSettlement = BudgetSettlementStoreTests.CreateEvidence(data, owner,
            UsageCostStatus.Calculated, 0.0005m, leakedReference);
        var rejectedSettlement = store.Settle(unsafeSettlement);
        Assert.Equal(BudgetSettlementDisposition.Rejected, rejectedSettlement.Disposition);
        Assert.Equal("settlement-evidence-reference-invalid", rejectedSettlement.Reason);
        var snapshot = store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        foreach (var format in new[] { "N", "D", "B", "P", "X" })
        {
            var token = owner.OwnerToken.ToString(format);
            Assert.DoesNotContain(snapshot.Audit, audit => audit.EvidenceReference?.Contains(
                token, StringComparison.OrdinalIgnoreCase) == true);
            Assert.DoesNotContain(snapshot.Disputes, dispute => dispute.ConflictingEvidenceReference?.Contains(
                token, StringComparison.OrdinalIgnoreCase) == true);
        }
        Assert.Empty(snapshot.Reservations.Single().UnacceptedSettlementEvidence);
        Assert.Equal(data.BoundAmount, snapshot.EmployeeExposure.CurrentOutstanding);
        Assert.All(snapshot.Audit, audit => audit.EnsureValid());
    }

    [Fact]
    public void AuditClassifiesRejectedOperationsWithoutInventingLifecycleTransitions()
    {
        var data = new BudgetReservationStoreTestData();
        var owner = Assert.IsType<BudgetReservationHandle>(data.Store.TryReserve(data.CreateRequest()).OwnerHandle);
        var beforeDispatch = data.Store.AuthorizeFirstDispatch(owner);
        Assert.Equal(DispatchDisposition.AuthorizationNotConsumed, beforeDispatch.Disposition);
        Assert.False(data.Store.RecordAuthorizationConsumption(owner,
            data.CreateConsumption(owner, issued: data.Clock.GetUtcNow().AddSeconds(1))));
        var conflictingRequest = data.CreateRequest(requestId: owner.RequestId);
        conflictingRequest = conflictingRequest with
        {
            Correlation = conflictingRequest.Correlation with { ExecutionId = Guid.NewGuid() }
        };
        var conflict = data.Store.TryReserve(conflictingRequest);
        Assert.Equal(BudgetReservationDisposition.Conflict, conflict.Disposition);
        var audit = data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period).Audit;

        Assert.Contains(audit, x => x.Kind == BudgetAuditEventKind.DispatchRejected &&
            x.PreviousState == BudgetReservationStatus.Reserved && x.ResultingState == BudgetReservationStatus.Reserved);
        Assert.Contains(audit, x => x.Kind == BudgetAuditEventKind.AuthorizationConsumptionRejected &&
            x.PreviousState == BudgetReservationStatus.Reserved && x.ResultingState == BudgetReservationStatus.Reserved);
        Assert.Contains(audit, x => x.Kind == BudgetAuditEventKind.OperationRejected &&
            x.ReasonOrDisposition == "conflicting-request-replay" &&
            x.PreviousState == BudgetReservationStatus.Reserved && x.ResultingState == BudgetReservationStatus.Reserved);
        Assert.All(audit, entry => entry.EnsureValid());
        Assert.Equal(BudgetReservationStatus.Reserved, data.Store.FindByRequestId(owner.RequestId)!.Status);
        Assert.Equal(data.BoundAmount, data.Store.GetSnapshot("org-1", "employee-1",
            BudgetReservationStoreTestData.Period).EmployeeExposure.CurrentOutstanding);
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

    [Fact]
    public void RejectedReservationAuditOmitsUntrustedCallerProvenance()
    {
        var data = new BudgetReservationStoreTestData();
        var trustedMismatch = data.CreateRequest() with
        {
            Correlation = data.CreateRequest().Correlation with
            {
                Provider = "provider-secret-8c3d",
                RequestedModel = "model-secret-7e2a",
                RequestedProcessingTier = "tier-secret-9f1b"
            },
            BudgetPolicy = data.Policy with { ApprovalReference = "budget-approval-secret-5a4c" },
            MonetaryBound = data.CreateRequest().MonetaryBound with
            {
                Policy = data.CreateRequest().MonetaryBound.Policy with { ApprovalReference = "bound-approval-secret-6b7d" }
            }
        };
        var rejected = data.Store.TryReserve(trustedMismatch);
        Assert.False(rejected.Created);
        Assert.Null(rejected.OwnerHandle);

        var unknown = data.CreateRequest() with
        {
            Correlation = data.CreateRequest().Correlation with { EmployeeId = "untrusted-employee-2c4f" }
        };
        Assert.False(data.Store.TryReserve(unknown).Created);
        var audit = data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period).Audit;
        var first = Assert.Single(audit, x => x.RequestId == trustedMismatch.Correlation.RequestId &&
            x.Kind == BudgetAuditEventKind.PreReservationRejected);
        Assert.Equal("org-1", first.OrganizationId);
        Assert.Equal("employee-1", first.EmployeeId);
        Assert.Null(first.Provider);
        Assert.Null(first.RequestedModel);
        Assert.Null(first.RequestedProcessingTier);
        Assert.Null(first.BudgetApprovalReference);
        Assert.Null(first.MonetaryBoundApprovalReference);
        var second = Assert.Single(audit, x => x.RequestId == unknown.Correlation.RequestId &&
            x.Kind == BudgetAuditEventKind.PreReservationRejected);
        Assert.Equal("org-1", second.OrganizationId);
        Assert.Null(second.EmployeeId);
        Assert.Null(second.RegisteredAgentKey);
        var publishedText = string.Join("|", audit.SelectMany(x => new[]
        {
            x.OrganizationId, x.EmployeeId, x.RegisteredAgentKey, x.Provider, x.RequestedModel,
            x.RequestedProcessingTier, x.BudgetApprovalReference, x.MonetaryBoundApprovalReference,
            x.ReasonOrDisposition, x.EvidenceReference
        }));
        Assert.DoesNotContain("provider-secret-8c3d", publishedText, StringComparison.Ordinal);
        Assert.DoesNotContain("model-secret-7e2a", publishedText, StringComparison.Ordinal);
        Assert.DoesNotContain("tier-secret-9f1b", publishedText, StringComparison.Ordinal);
        Assert.DoesNotContain("budget-approval-secret-5a4c", publishedText, StringComparison.Ordinal);
        Assert.DoesNotContain("bound-approval-secret-6b7d", publishedText, StringComparison.Ordinal);
        Assert.DoesNotContain("untrusted-employee-2c4f", publishedText, StringComparison.Ordinal);
        Assert.Equal(0m, data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period)
            .EmployeeExposure.CurrentOutstanding);
    }

    [Fact]
    public void UnresolvedReasonCannotExposeOwnerTokenAndControlledReasonRemainsSupported()
    {
        var data = new BudgetReservationStoreTestData();
        var owner = BudgetSettlementStoreTests.Dispatch(data);
        var tokenFormats = new[] { "N", "D", "B", "P", "X" }
            .Select(format => owner.OwnerToken.ToString(format)).ToArray();

        var rejected = tokenFormats.Select(token => data.Store.MarkUnresolved(owner.RequestId, token)).ToArray();
        Assert.All(rejected, result => Assert.Equal(BudgetOperationDisposition.Rejected, result.Disposition));
        var beforeClassification = data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.All(beforeClassification.Audit, audit =>
        {
            foreach (var token in tokenFormats)
            {
                Assert.DoesNotContain(token, audit.ReasonOrDisposition, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(token, audit.EvidenceReference ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            }
        });
        Assert.Equal(data.BoundAmount, beforeClassification.EmployeeExposure.CurrentOutstanding);
        Assert.Equal(BudgetOperationDisposition.Succeeded,
            data.Store.MarkUnresolved(owner.RequestId, "synthetic-unknown-usage").Disposition);
        var afterClassification = data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.Equal(BudgetReservationStatus.Unresolved, afterClassification.Reservations.Single().Status);
        Assert.Equal(data.BoundAmount, afterClassification.EmployeeExposure.CurrentOutstanding);
        Assert.All(afterClassification.Audit, audit =>
        {
            foreach (var token in tokenFormats)
            {
                Assert.DoesNotContain(token, audit.ReasonOrDisposition, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(token, audit.EvidenceReference ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            }
        });
    }

    [Theory]
    [InlineData(nameof(BudgetStoreFailurePoint.BeforeCriticalFallbackPreparation))]
    [InlineData(nameof(BudgetStoreFailurePoint.BeforeCriticalFallbackAuditValidation))]
    [InlineData(nameof(BudgetStoreFailurePoint.BeforeCriticalFallbackPublication))]
    public void FailedCriticalFallbackLeavesCommittedStateUntouchedAndFailClosedLatchActive(string failurePoint)
    {
        var data = new BudgetReservationStoreTestData();
        var fallbackFailure = Enum.Parse<BudgetStoreFailurePoint>(failurePoint);
        var store = new InMemoryBudgetReservationStore(data.PolicyCollection, data.Clock,
            new HashSet<BudgetStoreFailurePoint>
            {
                BudgetStoreFailurePoint.DuringConflictPreparation,
                BudgetStoreFailurePoint.BeforeCriticalProtectionPublication,
                fallbackFailure
            });
        var dispatchedOwner = BudgetSettlementStoreTests.DispatchWithStore(data, store);
        var qualifyingOwner = BudgetSettlementStoreTests.DispatchWithStore(data, store, data.CreateRequest(agent: "SRE"));
        var accepted = BudgetSettlementStoreTests.CreateEvidence(data, dispatchedOwner,
            UsageCostStatus.Calculated, 0.0005m, "committed-before-fallback-failure", store: store);
        Assert.Equal(BudgetSettlementDisposition.Settled, store.Settle(accepted).Disposition);
        var pendingOwner = Assert.IsType<BudgetReservationHandle>(store.TryReserve(data.CreateRequest()).OwnerHandle);
        Assert.True(store.RecordAuthorizationConsumption(pendingOwner, data.CreateConsumption(pendingOwner, store: store)));
        var before = store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        var competing = BudgetSettlementStoreTests.CreateEvidence(data, dispatchedOwner,
            UsageCostStatus.Calculated, 0.0015m, "fallback-publication-failure", store: store);

        var result = store.Settle(competing);

        Assert.Equal(BudgetSettlementDisposition.OperationalFailure, result.Disposition);
        Assert.False(result.Settled);
        Assert.Contains("not published", result.Reason, StringComparison.OrdinalIgnoreCase);
        var after = store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.True(after.FailClosed);
        Assert.False(after.OrganizationSuspended);
        Assert.False(after.EmployeeSuspended);
        Assert.Empty(after.Incidents);
        Assert.Equal(before.Audit, after.Audit);
        Assert.Equal(before.EmployeeExposure, after.EmployeeExposure);
        Assert.Equal(before.OrganizationExposure, after.OrganizationExposure);
        var dispatched = store.FindByRequestId(dispatchedOwner.RequestId)!;
        Assert.Equal(0.0005m, dispatched.AcceptedActual!.AuthoritativeTotal);
        Assert.Empty(dispatched.Conflicts);
        Assert.Empty(dispatched.Incidents);
        Assert.Empty(dispatched.UnacceptedSettlementEvidence);
        Assert.Equal(BudgetReservationStatus.Settled, dispatched.Status);
        var pending = store.FindByRequestId(pendingOwner.RequestId)!;
        Assert.Equal(BudgetReservationStatus.Reserved, pending.Status);
        Assert.False(store.AuthorizeFirstDispatch(pendingOwner).MayTransmit);
        Assert.Equal(BudgetReservationDisposition.OperationalFailure, store.TryReserve(data.CreateRequest()).Disposition);
        var lateActual = BudgetSettlementStoreTests.CreateEvidence(data, qualifyingOwner,
            UsageCostStatus.Calculated, 0.0005m, "qualifying-settlement-after-fail-closed", store: store);
        Assert.Equal(BudgetSettlementDisposition.Settled, store.Settle(lateActual).Disposition);
        Assert.Equal(0.0005m, store.FindByRequestId(qualifyingOwner.RequestId)!.AcceptedActual!.AuthoritativeTotal);
        Assert.True(store.GetSnapshot("org-1", "employee-2", BudgetReservationStoreTestData.Period).FailClosed);
    }

    [Fact]
    public void FailedConflictQualificationPublicationRetainsCandidateForSuccessfulRetry()
    {
        var data = new BudgetReservationStoreTestData();
        var store = new InMemoryBudgetReservationStore(data.PolicyCollection, data.Clock,
            new HashSet<BudgetStoreFailurePoint> { BudgetStoreFailurePoint.BeforeConflictQualificationPublication });
        var owner = BudgetSettlementStoreTests.DispatchWithStore(data, store);
        var accepted = BudgetSettlementStoreTests.CreateEvidence(data, owner,
            UsageCostStatus.Calculated, 0.0005m, "accepted-before-qualification-failure", store: store);
        Assert.Equal(BudgetSettlementDisposition.Settled, store.Settle(accepted).Disposition);
        var candidate = BudgetSettlementStoreTests.CreateEvidence(data, owner,
            UsageCostStatus.Calculated, 0.003m, "qualification-upgrade-failure", store: store);
        var unqualified = candidate with { PricingSnapshotIdentity = "unverified-pricing-snapshot" };
        Assert.Equal(BudgetSettlementDisposition.ConflictingEvidence, store.Settle(unqualified).Disposition);

        var failed = store.Settle(candidate);

        Assert.Equal(BudgetSettlementDisposition.OperationalFailure, failed.Disposition);
        Assert.False(failed.Settled);
        var retained = store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(0.0005m, retained.AcceptedActual!.AuthoritativeTotal);
        Assert.Equal(data.BoundAmount, retained.DisputeExposure);
        Assert.Null(retained.Conflicts.Single().QualifyingEvidence);
        Assert.Contains(retained.UnacceptedSettlementEvidence,
            x => x.ActualRecord.IsFinanciallyEquivalentTo(candidate.ActualRecord));
        Assert.Contains(retained.Incidents, x => x.Kind == "OperationalControlFailure");

        var retry = store.Settle(candidate);
        Assert.Equal(BudgetSettlementDisposition.ConflictProtectionIncreased, retry.Disposition);
        var committed = store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(0.0005m, committed.AcceptedActual!.AuthoritativeTotal);
        Assert.Equal(0.003m, committed.DisputeExposure);
        Assert.Equal(candidate, committed.Conflicts.Single().QualifyingEvidence);
        Assert.Empty(committed.UnacceptedSettlementEvidence);
    }

    [Fact]
    public void RetainedQualificationIsReconciledWithExistingConflictBeforeDistinctCandidatePublication()
    {
        var data = new BudgetReservationStoreTestData();
        var store = new InMemoryBudgetReservationStore(data.PolicyCollection, data.Clock,
            new HashSet<BudgetStoreFailurePoint> { BudgetStoreFailurePoint.BeforeConflictQualificationPublication });
        var owner = BudgetSettlementStoreTests.DispatchWithStore(data, store);
        var accepted = BudgetSettlementStoreTests.CreateEvidence(data, owner,
            UsageCostStatus.Calculated, 0.0005m, "r2-reconciliation-accepted", store: store);
        Assert.Equal(BudgetSettlementDisposition.Settled, store.Settle(accepted).Disposition);

        var candidateB = BudgetSettlementStoreTests.CreateEvidence(data, owner,
            UsageCostStatus.Calculated, 0.003m, "r2-reconciliation-b", store: store);
        var unqualifiedB = candidateB with { PricingSnapshotIdentity = "unverified-pricing-snapshot" };
        Assert.Equal(BudgetSettlementDisposition.ConflictingEvidence, store.Settle(unqualifiedB).Disposition);

        var failedBQualification = store.Settle(candidateB);
        Assert.Equal(BudgetSettlementDisposition.OperationalFailure, failedBQualification.Disposition);
        var retained = store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(0.0005m, retained.AcceptedActual!.AuthoritativeTotal);
        Assert.Single(retained.Conflicts);
        Assert.Null(retained.Conflicts.Single().QualifyingEvidence);
        Assert.Contains(retained.UnacceptedSettlementEvidence,
            x => x.ActualRecord.IsFinanciallyEquivalentTo(candidateB.ActualRecord));

        var candidateC = BudgetSettlementStoreTests.CreateEvidence(data, owner,
            UsageCostStatus.Calculated, 0.004m, "r2-reconciliation-c", store: store);
        var resultC = store.Settle(candidateC);

        Assert.Equal(BudgetSettlementDisposition.ConflictingEvidence, resultC.Disposition);
        var reservation = store.FindByRequestId(owner.RequestId)!;
        Assert.NotNull(reservation);
        Assert.Equal(0.0005m, reservation.AcceptedActual!.AuthoritativeTotal);
        Assert.Equal(2, reservation.Conflicts.Count);

        var conflictB = Assert.Single(reservation.Conflicts,
            x => x.ConflictingActualRecord?.IsFinanciallyEquivalentTo(candidateB.ActualRecord) == true);
        var conflictC = Assert.Single(reservation.Conflicts,
            x => x.ConflictingActualRecord?.IsFinanciallyEquivalentTo(candidateC.ActualRecord) == true);
        Assert.Equal(unqualifiedB, conflictB.OriginalCandidateEvidence);
        Assert.Equal(candidateB, conflictB.QualifyingEvidence);
        Assert.Equal(candidateC, conflictC.QualifyingEvidence);
        Assert.Equal(conflictB.IncidentId, conflictC.IncidentId);
        Assert.Equal(2, reservation.Conflicts.Select(x => x.DeduplicationIdentity).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(0.004m, reservation.DisputeExposure);
        Assert.Empty(reservation.UnacceptedSettlementEvidence);

        var account = store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.Equal(0.0005m, account.EmployeeExposure.SettledAmount);
        Assert.Equal(0.004m, account.EmployeeExposure.DisputeExposure);
        Assert.True(account.OrganizationSuspended);
        Assert.True(account.EmployeeSuspended);

        Assert.Equal(BudgetSettlementDisposition.EquivalentConflictReplay, store.Settle(candidateB).Disposition);
        Assert.Equal(BudgetSettlementDisposition.EquivalentConflictReplay, store.Settle(candidateC).Disposition);
        Assert.Equal(0.004m, store.FindByRequestId(owner.RequestId)!.DisputeExposure);
        Assert.Equal(0.0005m, store.GetSnapshot("org-1", "employee-1",
            BudgetReservationStoreTestData.Period).EmployeeExposure.SettledAmount);
    }

    private static InMemoryBudgetReservationStore CreateFaultedStore(BudgetReservationStoreTestData data,
        BudgetStoreFailurePoint point) => new(data.PolicyCollection, data.Clock, new HashSet<BudgetStoreFailurePoint> { point });
}
