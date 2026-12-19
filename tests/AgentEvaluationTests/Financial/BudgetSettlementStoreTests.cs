using Organization.Application.Services.Financial;
using Organization.Contracts.Financial;
using Organization.Infrastructure.Financial;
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
        data.Clock.Advance(TimeSpan.FromSeconds(10));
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
        var completedAt = reservation.DispatchAuthorizedAtUtc!.Value.AddSeconds(2);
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
    public void CheckedComponentTotalOverflowRejectsSettlementWithoutChangingExposure()
    {
        var data = new BudgetReservationStoreTestData();
        var owner = Dispatch(data);
        var evidence = CreateEvidence(data, owner, UsageCostStatus.Calculated, 0.0005m,
            "component-total-overflow");
        var malformedRecord = evidence.ActualRecord with
        {
            InputCost = decimal.MaxValue,
            CachedInputCost = 1m,
            TotalCost = decimal.MaxValue
        };
        var malformed = evidence with
        {
            ActualRecord = malformedRecord,
            AuthoritativeTotal = decimal.MaxValue
        };

        Assert.False(FinancialUsageCostRecordValidator.TryValidate(malformedRecord, out var validationReason));
        Assert.Contains("overflow", validationReason, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(BudgetSettlementDisposition.Rejected, data.Store.Settle(malformed).Disposition);
        var retained = data.Store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(BudgetReservationStatus.Dispatched, retained.Status);
        Assert.Null(retained.AcceptedActual);
        Assert.Equal(data.BoundAmount, retained.CurrentOutstanding);
        Assert.Equal(0m, data.Store.GetSnapshot("org-1", "employee-1",
            BudgetReservationStoreTestData.Period).EmployeeExposure.SettledAmount);
    }

    [Fact]
    public void ActualSettledExpenditureAggregationOverflowDoesNotPartiallyCommitSecondSettlement()
    {
        var data = new BudgetReservationStoreTestData(organizationLimit: 0.02m, employeeLimit: 0.01m);
        var firstOwner = Dispatch(data);
        var secondOwner = Dispatch(data);
        var first = CreateEvidence(data, firstOwner, UsageCostStatus.Calculated, decimal.MaxValue,
            "maximum-valid-settlement-one");
        Assert.Equal(BudgetSettlementDisposition.OverBoundIncident, data.Store.Settle(first).Disposition);
        var second = CreateEvidence(data, secondOwner, UsageCostStatus.Calculated, 1m,
            "settlement-aggregate-overflow");

        var failed = data.Store.Settle(second);

        Assert.Equal(BudgetSettlementDisposition.OperationalFailure, failed.Disposition);
        var committedFirst = data.Store.FindByRequestId(firstOwner.RequestId)!;
        var retainedSecond = data.Store.FindByRequestId(secondOwner.RequestId)!;
        Assert.Equal(decimal.MaxValue, committedFirst.AcceptedActual!.AuthoritativeTotal);
        Assert.Null(retainedSecond.AcceptedActual);
        Assert.Equal(BudgetReservationStatus.Dispatched, retainedSecond.Status);
        Assert.Equal(data.BoundAmount, retainedSecond.CurrentOutstanding);
        Assert.Contains(retainedSecond.UnacceptedSettlementEvidence,
            x => x.ActualRecord.IsFinanciallyEquivalentTo(second.ActualRecord));
        var exposure = data.Store.GetSnapshot("org-1", "employee-1",
            BudgetReservationStoreTestData.Period).EmployeeExposure;
        Assert.Equal(decimal.MaxValue, exposure.SettledAmount);
        Assert.Equal(data.BoundAmount, exposure.CurrentOutstanding);
    }

    [Fact]
    public void ActualDisputeAggregationOverflowLeavesSecondConflictUnpublished()
    {
        var data = new BudgetReservationStoreTestData(organizationLimit: 0.02m, employeeLimit: 0.01m);
        var firstOwner = Dispatch(data);
        var secondOwner = Dispatch(data);
        var firstAccepted = CreateEvidence(data, firstOwner, UsageCostStatus.Calculated, 0.0005m,
            "dispute-overflow-first-accepted");
        var secondAccepted = CreateEvidence(data, secondOwner, UsageCostStatus.Calculated, 0.0005m,
            "dispute-overflow-second-accepted");
        Assert.Equal(BudgetSettlementDisposition.Settled, data.Store.Settle(firstAccepted).Disposition);
        Assert.Equal(BudgetSettlementDisposition.Settled, data.Store.Settle(secondAccepted).Disposition);
        var firstConflict = CreateEvidence(data, firstOwner, UsageCostStatus.Calculated, decimal.MaxValue,
            "dispute-overflow-first-candidate");
        Assert.Equal(BudgetSettlementDisposition.ConflictingEvidence,
            data.Store.Settle(firstConflict).Disposition);
        var secondConflict = CreateEvidence(data, secondOwner, UsageCostStatus.Calculated, decimal.MaxValue,
            "dispute-overflow-second-candidate");

        var failed = data.Store.Settle(secondConflict);

        Assert.Equal(BudgetSettlementDisposition.OperationalFailure, failed.Disposition);
        var first = data.Store.FindByRequestId(firstOwner.RequestId)!;
        var second = data.Store.FindByRequestId(secondOwner.RequestId)!;
        Assert.Single(first.Conflicts);
        Assert.Equal(decimal.MaxValue, first.DisputeExposure);
        Assert.Empty(second.Conflicts);
        Assert.Equal(0.0005m, second.AcceptedActual!.AuthoritativeTotal);
        Assert.Contains(second.UnacceptedSettlementEvidence,
            x => x.ActualRecord.IsFinanciallyEquivalentTo(secondConflict.ActualRecord));
        var account = data.Store.GetSnapshot("org-1", "employee-1",
            BudgetReservationStoreTestData.Period);
        Assert.Single(account.Disputes);
        Assert.Equal(decimal.MaxValue, account.EmployeeExposure.DisputeExposure);
    }

    [Fact]
    public void NewlyQualifyingConflictBeforeAnyAcceptedActualIncreasesProtectionWithoutSettling()
    {
        var data = new BudgetReservationStoreTestData();
        var store = new InMemoryBudgetReservationStore(data.PolicyCollection, data.Clock,
            new HashSet<BudgetStoreFailurePoint> { BudgetStoreFailurePoint.BeforeSettlementPublication });
        var owner = DispatchWithStore(data, store);
        var earlierCandidate = CreateEvidence(data, owner, UsageCostStatus.Calculated, 0.0005m,
            "pre-acceptance-earlier-candidate", store: store);
        Assert.Equal(BudgetSettlementDisposition.OperationalFailure, store.Settle(earlierCandidate).Disposition);
        var candidate = CreateEvidence(data, owner, UsageCostStatus.Calculated, 0.003m,
            "pre-acceptance-conflict-candidate", store: store);
        var unqualified = candidate with { PricingSnapshotIdentity = "unverified-pricing-snapshot" };

        var firstConflict = store.Settle(unqualified);

        Assert.Equal(BudgetSettlementDisposition.ConflictingEvidence, firstConflict.Disposition);
        Assert.Null(firstConflict.AcceptedActualAmount);
        Assert.False(firstConflict.Settled);
        Assert.Equal(data.BoundAmount, firstConflict.DisputeProtectionAmount);
        var beforeUpgrade = store.FindByRequestId(owner.RequestId)!;
        Assert.Null(beforeUpgrade.AcceptedActual);
        Assert.Equal(2, beforeUpgrade.Conflicts.Count);
        var retainedQualified = Assert.Single(beforeUpgrade.Conflicts,
            x => x.ConflictingActualRecord!.IsFinanciallyEquivalentTo(earlierCandidate.ActualRecord));
        Assert.Equal(earlierCandidate, retainedQualified.QualifyingEvidence);
        Assert.Null(retainedQualified.QualificationEstablishedAtUtc);
        var unqualifiedConflict = Assert.Single(beforeUpgrade.Conflicts,
            x => x.ConflictingActualRecord!.IsFinanciallyEquivalentTo(candidate.ActualRecord));
        Assert.Equal(unqualified, unqualifiedConflict.OriginalCandidateEvidence);
        Assert.Null(unqualifiedConflict.QualifyingEvidence);

        var upgraded = store.Settle(candidate);

        Assert.Equal(BudgetSettlementDisposition.ConflictProtectionIncreased, upgraded.Disposition);
        Assert.Null(upgraded.AcceptedActualAmount);
        Assert.False(upgraded.Settled);
        Assert.Equal(0.003m, upgraded.DisputeProtectionAmount);
        var afterUpgrade = store.FindByRequestId(owner.RequestId)!;
        Assert.Null(afterUpgrade.AcceptedActual);
        Assert.Equal(0.003m, afterUpgrade.DisputeExposure);
        var upgradedConflict = Assert.Single(afterUpgrade.Conflicts,
            x => x.ConflictingActualRecord!.IsFinanciallyEquivalentTo(candidate.ActualRecord));
        Assert.Equal(unqualified, upgradedConflict.OriginalCandidateEvidence);
        Assert.Equal(candidate, upgradedConflict.QualifyingEvidence);
        Assert.NotNull(upgradedConflict.QualificationEstablishedAtUtc);
        Assert.Equal(BudgetSettlementDisposition.EquivalentConflictReplay, store.Settle(candidate).Disposition);
        Assert.Equal(0.003m, store.FindByRequestId(owner.RequestId)!.DisputeExposure);
        Assert.Null(store.FindByRequestId(owner.RequestId)!.AcceptedActual);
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

    [Theory]
    [InlineData("before-dispatch", false)]
    [InlineData("at-dispatch", true)]
    [InlineData("after-dispatch", true)]
    public void UsageCompletionMustNotPrecedeCommittedDispatch(string timing, bool qualifies)
    {
        var data = new BudgetReservationStoreTestData();
        var owner = Assert.IsType<BudgetReservationHandle>(data.Store.TryReserve(data.CreateRequest()).OwnerHandle);
        Assert.True(data.Store.RecordAuthorizationConsumption(owner, data.CreateConsumption(owner)));
        var dispatchTime = data.Clock.GetUtcNow().AddSeconds(2);
        data.Clock.SetUtcNow(dispatchTime);
        var dispatch = data.Store.AuthorizeFirstDispatch(owner);
        Assert.True(dispatch.MayTransmit);
        var calculationTime = dispatchTime.AddSeconds(3);
        var evidence = CreateEvidence(data, owner, UsageCostStatus.Calculated, 0.0005m,
            $"dispatch-chronology-{timing}", calculationTime);
        var completionTime = timing switch
        {
            "before-dispatch" => dispatchTime.AddTicks(-1),
            "at-dispatch" => dispatchTime,
            "after-dispatch" => dispatchTime.AddTicks(1),
            _ => throw new ArgumentOutOfRangeException(nameof(timing))
        };
        evidence = evidence with
        {
            OriginalUsageRecord = evidence.OriginalUsageRecord with
            {
                CompletedAt = completionTime,
                Duration = completionTime - evidence.OriginalUsageRecord.StartedAt
            }
        };
        data.Clock.SetUtcNow(calculationTime);

        var result = data.Store.Settle(evidence);

        Assert.Equal(qualifies ? BudgetSettlementDisposition.Settled : BudgetSettlementDisposition.Rejected,
            result.Disposition);
        var reservation = data.Store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(qualifies ? BudgetReservationStatus.Settled : BudgetReservationStatus.Dispatched, reservation.Status);
        Assert.Equal(dispatchTime, reservation.DispatchAuthorizedAtUtc);
        Assert.Equal(qualifies ? 0m : data.BoundAmount,
            data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period)
                .EmployeeExposure.CurrentOutstanding);
    }

    [Fact]
    public void NewlyQualifyingEquivalentConflictRaisesProtectionWithoutRepostingAcceptedActual()
    {
        var data = new BudgetReservationStoreTestData();
        var owner = Dispatch(data);
        var accepted = CreateEvidence(data, owner, UsageCostStatus.Calculated, 0.0005m,
            "r2-conflict-accepted");
        Assert.Equal(BudgetSettlementDisposition.Settled, data.Store.Settle(accepted).Disposition);
        var competing = CreateEvidence(data, owner, UsageCostStatus.Calculated, 0.003m,
            "r2-conflict-candidate");
        var unqualified = competing with { PricingSnapshotIdentity = "unverified-pricing-snapshot" };

        var firstConflict = data.Store.Settle(unqualified);

        Assert.Equal(BudgetSettlementDisposition.ConflictingEvidence, firstConflict.Disposition);
        Assert.False(firstConflict.Settled);
        Assert.Equal(data.BoundAmount, firstConflict.DisputeProtectionAmount);
        var firstSnapshot = data.Store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(0.0005m, firstSnapshot.AcceptedActual!.AuthoritativeTotal);
        Assert.Single(firstSnapshot.Conflicts);
        Assert.Equal(data.BoundAmount, firstSnapshot.DisputeExposure);
        var originalConflict = Assert.Single(firstSnapshot.Conflicts);
        Assert.Equal(unqualified, originalConflict.OriginalCandidateEvidence);
        Assert.Null(originalConflict.QualifyingEvidence);
        var incidentId = originalConflict.IncidentId;

        var upgraded = data.Store.Settle(competing);

        Assert.Equal(BudgetSettlementDisposition.ConflictProtectionIncreased, upgraded.Disposition);
        Assert.False(upgraded.Settled);
        Assert.Equal(0.0005m, upgraded.AcceptedActualAmount);
        Assert.Equal(0.003m, upgraded.DisputeProtectionAmount);
        var upgradedSnapshot = data.Store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(0.0005m, upgradedSnapshot.AcceptedActual!.AuthoritativeTotal);
        var upgradedConflict = Assert.Single(upgradedSnapshot.Conflicts);
        Assert.Equal(unqualified, upgradedConflict.OriginalCandidateEvidence);
        Assert.Equal(competing, upgradedConflict.QualifyingEvidence);
        Assert.Equal(incidentId, upgradedConflict.IncidentId);
        Assert.Equal(0.003m, upgradedSnapshot.DisputeExposure);
        Assert.Contains(data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period).Audit,
            x => x.Kind == BudgetAuditEventKind.SettlementConflict &&
                x.ReasonOrDisposition == "conflict-protection-increased" && x.IncidentId == incidentId &&
                x.DisputeExposure == 0.003m);
        Assert.Equal(0.0005m, data.Store.GetSnapshot("org-1", "employee-1",
            BudgetReservationStoreTestData.Period).EmployeeExposure.SettledAmount);
        var unqualifiedReplay = data.Store.Settle(unqualified);
        Assert.Equal(BudgetSettlementDisposition.EquivalentConflictReplay, unqualifiedReplay.Disposition);
        Assert.Equal(competing, data.Store.FindByRequestId(owner.RequestId)!.Conflicts.Single().QualifyingEvidence);
        var replay = data.Store.Settle(competing);
        Assert.Equal(BudgetSettlementDisposition.EquivalentConflictReplay, replay.Disposition);
        Assert.Equal(0.003m, replay.DisputeProtectionAmount);
        Assert.Equal(0.0005m, data.Store.GetSnapshot("org-1", "employee-1",
            BudgetReservationStoreTestData.Period).EmployeeExposure.SettledAmount);
    }
}
