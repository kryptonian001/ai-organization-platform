using System.Collections.Frozen;
using Organization.Contracts.Financial;

namespace AgentEvaluationTests.Financial;

public sealed class BudgetReservationStoreTests
{
    [Fact]
    public void BudgetPeriodRejectsDefaultAndHandlesUtcMonthBoundariesAndMaximumMonth()
    {
        Assert.Throws<InvalidOperationException>(() => default(BudgetPeriod).EnsureValid());
        Assert.Throws<ArgumentOutOfRangeException>(() => new BudgetPeriod(0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BudgetPeriod(2026, 13));

        var february = BudgetPeriod.FromUtc(new DateTimeOffset(2026, 3, 1, 1, 0, 0, TimeSpan.FromHours(2)));
        Assert.Equal(new BudgetPeriod(2026, 2), february);
        Assert.Equal(new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero), february.StartUtc);
        Assert.Equal(new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero), february.EndExclusiveUtc);
        Assert.True(february.Contains(new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero)));
        Assert.False(february.Contains(new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero)));

        var lastMonth = new BudgetPeriod(9999, 12);
        Assert.Null(lastMonth.EndExclusiveUtc);
        Assert.True(lastMonth.Contains(new DateTimeOffset(9999, 12, 31, 23, 59, 59, TimeSpan.Zero)));
        Assert.True(new BudgetPeriod(2026, 2).CompareTo(new BudgetPeriod(2026, 3)) < 0);
        var data = new BudgetReservationStoreTestData();
        Assert.Throws<InvalidOperationException>(() => data.Store.GetSnapshot("org-1", "employee-1", default));
    }

    [Fact]
    public void IdentityMappingAndPolicyCollectionRejectInvalidTrustedInputs()
    {
        Assert.Throws<ArgumentException>(() => new BudgetIdentityMapping("org-1",
            [new KeyValuePair<string, string>("CTO", "same"), new("SRE", "same")], ["CTO", "SRE"]));
        Assert.Throws<ArgumentException>(() => new BudgetIdentityMapping("org-1",
            [new KeyValuePair<string, string>("CTO", "employee-1")], ["CTO", "SRE"]));
        Assert.Throws<ArgumentException>(() => new BudgetIdentityMapping("org-1",
            [new KeyValuePair<string, string>("CTO", "employee-1"), new("SRE", "employee-2")], ["CTO"]));
        Assert.False(new BudgetIdentityMapping("org-1",
            [new KeyValuePair<string, string>("CTO", "employee-1")], ["CTO"])
            .TryResolveEmployeeId("unknown-agent", out _));
        Assert.Throws<ArgumentException>(() => new BudgetIdentityMapping("org-1",
            [new KeyValuePair<string, string>("\u00e9", "employee-1"), new("e\u0301", "employee-2")],
            ["\u00e9", "e\u0301"]));
        Assert.False(new BudgetIdentityMapping("org-1",
            [new KeyValuePair<string, string>("CTO", "employee-1")], ["CTO"])
            .TryResolveEmployeeId("CTO\u0001", out _));

        var data = new BudgetReservationStoreTestData();
        var invalid = data.Policy with
        {
            EmployeeAllocations = new Dictionary<string, decimal>(StringComparer.Ordinal)
            {
                ["employee-1"] = 0.003m,
                ["employee-2"] = 0.003m
            }.ToFrozenDictionary(StringComparer.Ordinal)
        };
        Assert.Throws<ArgumentException>(() => new ImmutableBudgetPolicyCollection("org-1", data.Mapping, [invalid]));

        var production = data.Policy with { ProductionAuthorized = true };
        Assert.Throws<ArgumentException>(() => new ImmutableBudgetPolicyCollection("org-1", data.Mapping, [production]));
        Assert.Throws<ArgumentException>(() => new ImmutableBudgetPolicyCollection("other-org", data.Mapping, [data.Policy]));
    }

    [Fact]
    public void PolicyCollectionRequiresExactAllocationsAndUniquePolicyEvidence()
    {
        var data = new BudgetReservationStoreTestData(includeAprilPolicy: true);
        var april = data.PolicyCollection.Policies.Single(x => x.Period == new BudgetPeriod(2026, 4));
        var wrongAllocationSets = new[]
        {
            data.Policy with
            {
                EmployeeAllocations = new Dictionary<string, decimal>(StringComparer.Ordinal)
                {
                    ["employee-1"] = 0.001m
                }.ToFrozenDictionary(StringComparer.Ordinal)
            },
            data.Policy with
            {
                EmployeeAllocations = new Dictionary<string, decimal>(StringComparer.Ordinal)
                {
                    ["employee-1"] = 0.001m,
                    ["employee-2"] = 0.001m,
                    ["unregistered"] = 0m
                }.ToFrozenDictionary(StringComparer.Ordinal)
            }
        };
        Assert.All(wrongAllocationSets, policy => Assert.Throws<ArgumentException>(() =>
            new ImmutableBudgetPolicyCollection("org-1", data.Mapping, [policy])));

        var duplicateMonth = april with
        {
            Period = BudgetReservationStoreTestData.Period,
            ApprovedAtUtc = BudgetReservationStoreTestData.Period.StartUtc,
            EffectiveFromUtc = BudgetReservationStoreTestData.Period.StartUtc,
            EffectiveUntilUtc = BudgetReservationStoreTestData.Period.EndExclusiveUtc!.Value
        };
        var duplicates = new[]
        {
            april with { PolicyId = data.Policy.PolicyId },
            april with { PolicyEvidenceIdentity = data.Policy.PolicyEvidenceIdentity },
            april with { ApprovalReference = data.Policy.ApprovalReference },
            duplicateMonth
        };
        Assert.All(duplicates, duplicate => Assert.Throws<ArgumentException>(() =>
            new ImmutableBudgetPolicyCollection("org-1", data.Mapping, [data.Policy, duplicate])));

        Assert.Throws<ArgumentException>(() => new ImmutableBudgetPolicyCollection("org-1", data.Mapping,
            [data.Policy with { OrganizationLimit = -1m }]));
        Assert.Throws<ArgumentException>(() => new ImmutableBudgetPolicyCollection("org-1", data.Mapping,
            [data.Policy with { Currency = "EUR" }]));
        var overflowingAllocations = new Dictionary<string, decimal>(StringComparer.Ordinal)
        {
            ["employee-1"] = decimal.MaxValue,
            ["employee-2"] = decimal.MaxValue
        }.ToFrozenDictionary(StringComparer.Ordinal);
        Assert.Throws<OverflowException>(() => new ImmutableBudgetPolicyCollection("org-1", data.Mapping,
            [data.Policy with { OrganizationLimit = decimal.MaxValue, EmployeeAllocations = overflowingAllocations }]));
    }

    [Fact]
    public void PolicyResolutionHonorsApprovalEffectiveStartAndExactExpiryInstants()
    {
        var data = new BudgetReservationStoreTestData();
        var atApproval = data.Policy with
        {
            ApprovedAtUtc = BudgetReservationStoreTestData.InitialTime,
            EffectiveFromUtc = BudgetReservationStoreTestData.InitialTime,
            EffectiveUntilUtc = BudgetReservationStoreTestData.InitialTime.AddSeconds(1)
        };
        var policySource = new List<BudgetPolicyApprovalProvenance> { atApproval };
        var exactPolicy = new ImmutableBudgetPolicyCollection("org-1", data.Mapping, policySource);
        policySource.Clear();
        Assert.True(exactPolicy.TryGetPolicy(BudgetReservationStoreTestData.Period, out _));
        Assert.Equal(atApproval.PolicyId, exactPolicy.ResolveForAdmission("org-1", BudgetReservationStoreTestData.Period,
            BudgetReservationStoreTestData.InitialTime).PolicyId);

        var futureApproval = new ImmutableBudgetPolicyCollection("org-1", data.Mapping,
            [atApproval with { ApprovedAtUtc = BudgetReservationStoreTestData.InitialTime.AddSeconds(1) }]);
        Assert.Throws<InvalidOperationException>(() => futureApproval.ResolveForAdmission("org-1",
            BudgetReservationStoreTestData.Period, BudgetReservationStoreTestData.InitialTime));

        var futureEffective = new ImmutableBudgetPolicyCollection("org-1", data.Mapping,
            [atApproval with
            {
                EffectiveFromUtc = BudgetReservationStoreTestData.InitialTime.AddSeconds(1),
                EffectiveUntilUtc = BudgetReservationStoreTestData.InitialTime.AddSeconds(2)
            }]);
        Assert.Throws<InvalidOperationException>(() => futureEffective.ResolveForAdmission("org-1",
            BudgetReservationStoreTestData.Period, BudgetReservationStoreTestData.InitialTime));
        Assert.Throws<InvalidOperationException>(() => exactPolicy.ResolveForAdmission("org-1",
            BudgetReservationStoreTestData.Period, BudgetReservationStoreTestData.InitialTime.AddSeconds(1)));
    }

    [Fact]
    public void AdmissionIsAtomicAndDuplicateOrConflictingRequestNeverReturnsOwnership()
    {
        var data = new BudgetReservationStoreTestData();
        var request = data.CreateRequest();

        var created = data.Store.TryReserve(request);
        Assert.True(created.Created);
        Assert.NotNull(created.OwnerHandle);
        Assert.Equal(BudgetReservationDisposition.Created, created.Disposition);

        var duplicate = data.Store.TryReserve(request);
        Assert.Equal(BudgetReservationDisposition.DuplicateRequest, duplicate.Disposition);
        Assert.Null(duplicate.OwnerHandle);
        Assert.Equal(created.ReservationId, duplicate.ReservationId);

        var conflicting = request with
        {
            Correlation = request.Correlation with { ExecutionId = Guid.NewGuid() }
        };
        var conflict = data.Store.TryReserve(conflicting);
        Assert.Equal(BudgetReservationDisposition.Conflict, conflict.Disposition);
        Assert.Null(conflict.OwnerHandle);

        var snapshot = data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.Equal(data.BoundAmount, snapshot.OrganizationExposure.CurrentOutstanding);
        Assert.Equal(data.BoundAmount, snapshot.EmployeeExposure.CurrentOutstanding);
        Assert.Equal(0.001m, snapshot.EmployeeAvailable);
        Assert.Single(snapshot.Reservations);
        Assert.Equal(BudgetReservationStoreTestData.Period, snapshot.Reservations[0].ExposureEvaluationPeriod);
        Assert.DoesNotContain(typeof(BudgetReservationSnapshot).GetProperties(), property => property.Name.Contains("OwnerToken", StringComparison.Ordinal));
        var reservation = snapshot.Reservations[0];
        Assert.Throws<ArgumentException>(() => new BudgetReservationSnapshot(reservation.ReservationId,
            reservation.Correlation, reservation.OriginalPeriod, new BudgetPeriod(2026, 4),
            reservation.BudgetPolicy, reservation.MonetaryBound, reservation.Status,
            reservation.AuthorizationConsumption, reservation.Observations, reservation.AcceptedActual,
            reservation.CurrentOutstanding, reservation.PriorPeriodCarry, reservation.DisputeExposure,
            reservation.Conflicts, reservation.Incidents, reservation.Resolutions));

        var reservationSource = snapshot.Reservations.ToList();
        var copiedAccount = new BudgetAccountSnapshot(snapshot.OrganizationId, snapshot.EmployeeId, snapshot.Period,
            snapshot.Currency, snapshot.OrganizationLimit, snapshot.OrganizationExposure, snapshot.OrganizationSuspended,
            snapshot.EmployeeLimit, snapshot.EmployeeExposure, snapshot.EmployeeSuspended, reservationSource,
            snapshot.Disputes, snapshot.Incidents, snapshot.Audit, snapshot.IncidentResolutions);
        reservationSource.Clear();
        Assert.Single(copiedAccount.Reservations);
    }

    [Fact]
    public void DispatchRequiresCommittedConsumptionAndOnlyFirstTransitionAuthorizes()
    {
        var data = new BudgetReservationStoreTestData();
        var request = data.CreateRequest();
        var reservation = data.Store.TryReserve(request);
        var owner = Assert.IsType<BudgetReservationHandle>(reservation.OwnerHandle);

        var missing = data.Store.AuthorizeFirstDispatch(owner);
        Assert.Equal(DispatchDisposition.AuthorizationNotConsumed, missing.Disposition);
        Assert.False(missing.MayTransmit);
        Assert.Equal(BudgetReservationStatus.Reserved, data.Store.FindByRequestId(owner.RequestId)!.Status);

        var forged = owner with { OwnerToken = Guid.NewGuid() };
        var wrongOwner = data.Store.AuthorizeFirstDispatch(forged);
        Assert.Equal(DispatchDisposition.InvalidOwnership, wrongOwner.Disposition);
        Assert.False(wrongOwner.MayTransmit);
        Assert.Equal(DispatchDisposition.InvalidOwnership,
            data.Store.AuthorizeFirstDispatch(owner with { ReservationId = Guid.NewGuid() }).Disposition);
        Assert.Equal(DispatchDisposition.InvalidOwnership,
            data.Store.AuthorizeFirstDispatch(owner with { RequestId = Guid.NewGuid() }).Disposition);

        var consumption = data.CreateConsumption(owner);
        Assert.False(data.Store.RecordAuthorizationConsumption(owner,
            consumption with { IssuedAtUtc = data.Clock.GetUtcNow().AddMinutes(1) }));
        Assert.True(data.Store.RecordAuthorizationConsumption(owner, consumption));
        Assert.False(data.Store.RecordAuthorizationConsumption(owner, consumption));
        Assert.False(data.Store.RecordAuthorizationConsumption(owner, consumption with { Model = "different-model" }));
        Assert.Equal(consumption, data.Store.FindByRequestId(owner.RequestId)!.AuthorizationConsumption);

        var first = data.Store.AuthorizeFirstDispatch(owner);
        Assert.Equal(DispatchDisposition.AuthorizedFirstDispatch, first.Disposition);
        Assert.True(first.MayTransmit);
        var committedDispatchAt = data.Store.FindByRequestId(owner.RequestId)!.DispatchAuthorizedAtUtc;
        Assert.Equal(first.EvaluatedAtUtc, committedDispatchAt);
        data.Clock.Advance(TimeSpan.FromSeconds(10));
        var replay = data.Store.AuthorizeFirstDispatch(owner);
        Assert.Equal(DispatchDisposition.AlreadyDispatched, replay.Disposition);
        Assert.False(replay.MayTransmit);

        var final = data.Store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(BudgetReservationStatus.Dispatched, final.Status);
        Assert.Equal(committedDispatchAt, final.DispatchAuthorizedAtUtc);
        Assert.Equal(data.BoundAmount, final.CurrentOutstanding);
        var rejectedDispatches = data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period)
            .Audit.Where(x => x.Kind == BudgetAuditEventKind.DispatchRejected).ToArray();
        Assert.Contains(rejectedDispatches, audit => audit.PreviousState == BudgetReservationStatus.Reserved &&
            audit.ResultingState == BudgetReservationStatus.Reserved);
        Assert.Contains(rejectedDispatches, audit => audit.PreviousState == BudgetReservationStatus.Dispatched &&
            audit.ResultingState == BudgetReservationStatus.Dispatched);
    }

    [Fact]
    public void ReservationSnapshotRequiresDispatchEvidenceConsistentWithLifecycle()
    {
        var reservedData = new BudgetReservationStoreTestData();
        var reservedOwner = Assert.IsType<BudgetReservationHandle>(
            reservedData.Store.TryReserve(reservedData.CreateRequest()).OwnerHandle);
        var reserved = reservedData.Store.FindByRequestId(reservedOwner.RequestId)!;
        Assert.Throws<ArgumentException>(() => CopySnapshotWithDispatch(reserved,
            BudgetReservationStoreTestData.InitialTime));

        var dispatchedData = new BudgetReservationStoreTestData();
        var dispatchedOwner = BudgetSettlementStoreTests.Dispatch(dispatchedData);
        var dispatched = dispatchedData.Store.FindByRequestId(dispatchedOwner.RequestId)!;
        Assert.NotNull(dispatched.DispatchAuthorizedAtUtc);
        Assert.Throws<ArgumentException>(() => CopySnapshotWithDispatch(dispatched, null));

        var unresolvedData = new BudgetReservationStoreTestData();
        var unresolvedOwner = BudgetSettlementStoreTests.Dispatch(unresolvedData);
        Assert.Equal(BudgetOperationDisposition.Succeeded,
            unresolvedData.Store.MarkUnresolved(unresolvedOwner.RequestId, "synthetic-unknown-usage").Disposition);
        var unresolved = unresolvedData.Store.FindByRequestId(unresolvedOwner.RequestId)!;
        Assert.Throws<ArgumentException>(() => CopySnapshotWithDispatch(unresolved, null));

        var settledData = new BudgetReservationStoreTestData();
        var settledOwner = BudgetSettlementStoreTests.Dispatch(settledData);
        var actual = BudgetSettlementStoreTests.CreateEvidence(settledData, settledOwner,
            UsageCostStatus.Calculated, 0.0005m, "snapshot-dispatch-evidence");
        Assert.Equal(BudgetSettlementDisposition.Settled, settledData.Store.Settle(actual).Disposition);
        var settled = settledData.Store.FindByRequestId(settledOwner.RequestId)!;
        Assert.Throws<ArgumentException>(() => CopySnapshotWithDispatch(settled, null));

        var releasedData = new BudgetReservationStoreTestData();
        var releasedOwner = Assert.IsType<BudgetReservationHandle>(
            releasedData.Store.TryReserve(releasedData.CreateRequest()).OwnerHandle);
        Assert.Equal(BudgetOperationDisposition.Succeeded,
            releasedData.Store.ReleaseConfirmedNoDispatch(releasedOwner, "synthetic-no-send").Disposition);
        var released = releasedData.Store.FindByRequestId(releasedOwner.RequestId)!;
        Assert.Throws<ArgumentException>(() => CopySnapshotWithDispatch(released,
            BudgetReservationStoreTestData.InitialTime));

        static BudgetReservationSnapshot CopySnapshotWithDispatch(BudgetReservationSnapshot source,
            DateTimeOffset? dispatchAt) => new(source.ReservationId, source.Correlation, source.OriginalPeriod,
            source.ExposureEvaluationPeriod, source.BudgetPolicy, source.MonetaryBound, source.Status,
            source.AuthorizationConsumption, source.Observations, source.AcceptedActual,
            source.CurrentOutstanding, source.PriorPeriodCarry, source.DisputeExposure,
            source.Conflicts, source.Incidents, source.Resolutions, source.UnacceptedSettlementEvidence,
            source.WallClockObservedAtUtc, source.FinancialTimeWatermarkUtc, dispatchAt);
    }

    [Fact]
    public void DispatchResultMayTransmitOnlyForAuthorizedFirstDispatch()
    {
        foreach (var disposition in Enum.GetValues<DispatchDisposition>())
        {
            var result = new DispatchAuthorizationResult(disposition, Guid.NewGuid(), Guid.NewGuid(),
                BudgetReservationStoreTestData.InitialTime, null);
            Assert.Equal(disposition == DispatchDisposition.AuthorizedFirstDispatch, result.MayTransmit);
        }
        Assert.Throws<ArgumentException>(() => new DispatchAuthorizationResult((DispatchDisposition)int.MaxValue,
            Guid.NewGuid(), Guid.NewGuid(), BudgetReservationStoreTestData.InitialTime, null));
    }

    [Fact]
    public void ExpiredAuthorizationCannotDispatchAndDoesNotReleaseTheReservation()
    {
        var data = new BudgetReservationStoreTestData();
        var owner = Assert.IsType<BudgetReservationHandle>(data.Store.TryReserve(data.CreateRequest()).OwnerHandle);
        var expiry = data.Clock.GetUtcNow().AddMinutes(5);
        Assert.True(data.Store.RecordAuthorizationConsumption(owner,
            data.CreateConsumption(owner, expires: expiry)));

        data.Clock.SetUtcNow(expiry);
        var result = data.Store.AuthorizeFirstDispatch(owner);
        Assert.Equal(DispatchDisposition.AuthorizationExpired, result.Disposition);
        Assert.False(result.MayTransmit);
        data.Clock.SetUtcNow(expiry.AddTicks(1));
        Assert.Equal(DispatchDisposition.AuthorizationExpired, data.Store.AuthorizeFirstDispatch(owner).Disposition);
        var snapshot = data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.Equal(BudgetReservationStatus.Reserved, snapshot.Reservations.Single().Status);
        Assert.Equal(data.BoundAmount, snapshot.EmployeeExposure.CurrentOutstanding);
    }

    [Fact]
    public void ConfirmedReleaseIsIdempotentAndTerminalRequestIdentityIsRetained()
    {
        var data = new BudgetReservationStoreTestData();
        var request = data.CreateRequest();
        var owner = Assert.IsType<BudgetReservationHandle>(data.Store.TryReserve(request).OwnerHandle);

        var wrongOwner = data.Store.ReleaseConfirmedNoDispatch(owner with { OwnerToken = Guid.NewGuid() }, "synthetic-no-send");
        Assert.Equal(BudgetOperationDisposition.InvalidOwnership, wrongOwner.Disposition);
        Assert.Equal(data.BoundAmount, data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period)
            .EmployeeExposure.CurrentOutstanding);

        var released = data.Store.ReleaseConfirmedNoDispatch(owner, "synthetic-no-send");
        Assert.Equal(BudgetOperationDisposition.Succeeded, released.Disposition);
        var repeated = data.Store.ReleaseConfirmedNoDispatch(owner, "synthetic-no-send");
        Assert.Equal(BudgetOperationDisposition.Duplicate, repeated.Disposition);
        Assert.Equal(BudgetReservationStatus.Released, data.Store.FindByRequestId(owner.RequestId)!.Status);
        Assert.Equal(0m, data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period)
            .EmployeeExposure.CurrentOutstanding);

        var afterTerminal = data.Store.TryReserve(request);
        Assert.Equal(BudgetReservationDisposition.DuplicateRequest, afterTerminal.Disposition);
        Assert.Null(afterTerminal.OwnerHandle);
    }

    [Fact]
    public void UnresolvedDispatchRetainsCarryAndClockRegressionFailsClosed()
    {
        var data = new BudgetReservationStoreTestData(includeAprilPolicy: true);
        var owner = Assert.IsType<BudgetReservationHandle>(data.Store.TryReserve(data.CreateRequest()).OwnerHandle);
        Assert.True(data.Store.RecordAuthorizationConsumption(owner, data.CreateConsumption(owner)));
        Assert.True(data.Store.AuthorizeFirstDispatch(owner).MayTransmit);
        Assert.Equal(BudgetOperationDisposition.Succeeded, data.Store.MarkUnresolved(owner.RequestId, "synthetic-unknown-usage").Disposition);
        Assert.False(data.Store.AuthorizeFirstDispatch(owner).MayTransmit);
        Assert.Equal(BudgetOperationDisposition.InvalidState,
            data.Store.ReleaseConfirmedNoDispatch(owner, "synthetic-no-send").Disposition);

        data.Clock.SetUtcNow(new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero));
        var april = data.Store.GetSnapshot("org-1", "employee-1", new BudgetPeriod(2026, 4));
        Assert.Equal(data.BoundAmount, april.EmployeeExposure.PriorPeriodCarry);
        Assert.Equal(BudgetReservationStatus.Unresolved, data.Store.FindByRequestId(owner.RequestId)!.Status);

        data.Clock.SetUtcNow(BudgetReservationStoreTestData.InitialTime.AddMinutes(-1));
        var regressed = data.Store.TryReserve(data.CreateRequest(at: data.Clock.GetUtcNow()));
        Assert.Equal(BudgetReservationDisposition.OperationalFailure, regressed.Disposition);
        Assert.Null(regressed.OwnerHandle);
        Assert.Equal(data.BoundAmount, data.Store.GetSnapshot("org-1", "employee-1", new BudgetPeriod(2026, 3))
            .EmployeeExposure.CurrentOutstanding);
    }

    [Fact]
    public void DispatchAndConfirmedReleaseCannotBothCommitForOneReservation()
    {
        var releaseFirst = new BudgetReservationStoreTestData();
        var releaseOwner = Assert.IsType<BudgetReservationHandle>(releaseFirst.Store.TryReserve(releaseFirst.CreateRequest()).OwnerHandle);
        var release = releaseFirst.Store.ReleaseConfirmedNoDispatch(releaseOwner, "synthetic-no-send");
        var deniedDispatch = releaseFirst.Store.AuthorizeFirstDispatch(releaseOwner);
        Assert.Equal(BudgetOperationDisposition.Succeeded, release.Disposition);
        Assert.False(deniedDispatch.MayTransmit);
        Assert.Equal(BudgetReservationStatus.Released, releaseFirst.Store.FindByRequestId(releaseOwner.RequestId)!.Status);

        var dispatchFirst = new BudgetReservationStoreTestData();
        var dispatchOwner = Assert.IsType<BudgetReservationHandle>(dispatchFirst.Store.TryReserve(dispatchFirst.CreateRequest()).OwnerHandle);
        Assert.True(dispatchFirst.Store.RecordAuthorizationConsumption(dispatchOwner, dispatchFirst.CreateConsumption(dispatchOwner)));
        var authorized = dispatchFirst.Store.AuthorizeFirstDispatch(dispatchOwner);
        var deniedRelease = dispatchFirst.Store.ReleaseConfirmedNoDispatch(dispatchOwner, "synthetic-no-send");
        Assert.True(authorized.MayTransmit);
        Assert.Equal(BudgetOperationDisposition.InvalidState, deniedRelease.Disposition);
        Assert.Equal(BudgetReservationStatus.Dispatched, dispatchFirst.Store.FindByRequestId(dispatchOwner.RequestId)!.Status);
    }

    [Fact]
    public async Task OrganizationContentionNeverExceedsSharedCapacity()
    {
        var data = new BudgetReservationStoreTestData(organizationLimit: 0.002m, employeeLimit: 0.001m);
        const int contenders = 8;
        using var ready = new CountdownEvent(contenders);
        using var start = new ManualResetEventSlim();
        var tasks = Enumerable.Range(0, contenders).Select(index => Task.Run(() =>
        {
            var request = data.CreateRequest(agent: index % 2 == 0 ? "CTO" : "SRE");
            ready.Signal();
            start.Wait(TestContext.Current.CancellationToken);
            return data.Store.TryReserve(request);
        }, TestContext.Current.CancellationToken)).ToArray();

        Assert.True(ready.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        start.Set();
        var results = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(2, results.Count(x => x.Created));
        Assert.All(results.Where(x => !x.Created), result => Assert.Equal(BudgetReservationDisposition.InsufficientCapacity, result.Disposition));

        var orgView = data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.Equal(0.002m, orgView.OrganizationExposure.CurrentOutstanding);
        Assert.Equal(0m, orgView.OrganizationAvailable);
        var employeeTotals = new[] { "employee-1", "employee-2" }.Sum(employee =>
            data.Store.GetSnapshot("org-1", employee, BudgetReservationStoreTestData.Period).EmployeeExposure.CurrentOutstanding);
        Assert.Equal(0.002m, employeeTotals);
    }

    [Fact]
    public void FinancialExposureAvailableUsesCheckedMonetaryArithmetic()
    {
        var components = new FinancialExposureComponents(decimal.MaxValue, decimal.MaxValue, 1m, 0m);
        Assert.Throws<OverflowException>(() => components.Available(0m));
    }

    [Fact]
    public async Task EmployeeContentionCannotExceedTheSelectedEmployeeAllocation()
    {
        var data = new BudgetReservationStoreTestData(organizationLimit: 0.004m, employeeLimit: 0.001m);
        const int contenders = 8;
        using var ready = new CountdownEvent(contenders);
        using var start = new ManualResetEventSlim();
        var tasks = Enumerable.Range(0, contenders).Select(_ => Task.Run(() =>
        {
            var request = data.CreateRequest(agent: "CTO");
            ready.Signal();
            start.Wait(TestContext.Current.CancellationToken);
            return data.Store.TryReserve(request);
        }, TestContext.Current.CancellationToken)).ToArray();

        Assert.True(ready.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        start.Set();
        var results = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Single(results, x => x.Created);
        Assert.All(results.Where(x => !x.Created), result => Assert.Equal(BudgetReservationDisposition.InsufficientCapacity, result.Disposition));
        var account = data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.Equal(data.BoundAmount, account.EmployeeExposure.CurrentOutstanding);
        Assert.Equal(0m, account.EmployeeAvailable);
        Assert.Equal(data.BoundAmount, account.OrganizationExposure.CurrentOutstanding);
        Assert.Equal(0.003m, account.OrganizationAvailable);
    }

    [Fact]
    public void OrganizationAndEmployeeExposureBucketsReconcileAcrossRolloverAndSuspension()
    {
        var data = new BudgetReservationStoreTestData(organizationLimit: 0.01m,
            employeeLimit: 0.004m, includeAprilPolicy: true);
        var disputedOwner = BudgetSettlementStoreTests.Dispatch(data);
        var outstandingOwner = Assert.IsType<BudgetReservationHandle>(
            data.Store.TryReserve(data.CreateRequest(agent: "SRE")).OwnerHandle);
        Assert.True(data.Store.RecordAuthorizationConsumption(outstandingOwner,
            data.CreateConsumption(outstandingOwner)));
        var carriedOwner = BudgetSettlementStoreTests.DispatchWithStore(data, data.Store,
            data.CreateRequest(agent: "CTO"));
        Assert.Equal(BudgetOperationDisposition.Succeeded,
            data.Store.MarkUnresolved(carriedOwner.RequestId, "synthetic-unknown-usage").Disposition);
        var accepted = BudgetSettlementStoreTests.CreateEvidence(data, disputedOwner,
            UsageCostStatus.Calculated, 0.0005m, "bucket-reconcile-accepted");
        Assert.Equal(BudgetSettlementDisposition.Settled, data.Store.Settle(accepted).Disposition);
        var conflict = BudgetSettlementStoreTests.CreateEvidence(data, disputedOwner,
            UsageCostStatus.Calculated, 0.0015m, "bucket-reconcile-conflict");
        Assert.Equal(BudgetSettlementDisposition.ConflictingEvidence, data.Store.Settle(conflict).Disposition);

        var marchOrganization = data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        var marchEmployee2 = data.Store.GetSnapshot("org-1", "employee-2", BudgetReservationStoreTestData.Period);
        Assert.Equal(0.0005m, marchOrganization.OrganizationExposure.SettledAmount);
        Assert.Equal(marchOrganization.OrganizationExposure.SettledAmount,
            marchOrganization.EmployeeExposure.SettledAmount + marchEmployee2.EmployeeExposure.SettledAmount);
        Assert.Equal(marchOrganization.OrganizationExposure.CurrentOutstanding,
            marchOrganization.EmployeeExposure.CurrentOutstanding + marchEmployee2.EmployeeExposure.CurrentOutstanding);
        Assert.Equal(marchOrganization.OrganizationExposure.PriorPeriodCarry,
            marchOrganization.EmployeeExposure.PriorPeriodCarry + marchEmployee2.EmployeeExposure.PriorPeriodCarry);
        Assert.Equal(marchOrganization.OrganizationExposure.DisputeExposure,
            marchOrganization.EmployeeExposure.DisputeExposure + marchEmployee2.EmployeeExposure.DisputeExposure);

        var blockedAdmission = data.Store.TryReserve(data.CreateRequest(agent: "SRE"));
        Assert.Equal(BudgetReservationDisposition.SuspendedScope, blockedAdmission.Disposition);
        Assert.False(data.Store.AuthorizeFirstDispatch(outstandingOwner).MayTransmit);

        data.Clock.SetUtcNow(new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero));
        var organization = data.Store.GetSnapshot("org-1", "employee-1", new BudgetPeriod(2026, 4));
        var employee1 = data.Store.GetSnapshot("org-1", "employee-1", new BudgetPeriod(2026, 4));
        var employee2 = data.Store.GetSnapshot("org-1", "employee-2", new BudgetPeriod(2026, 4));
        Assert.True(organization.OrganizationSuspended);
        Assert.Equal(0m, organization.OrganizationExposure.SettledAmount);
        Assert.Equal(0m, organization.OrganizationExposure.CurrentOutstanding);
        Assert.Equal(0.002m, organization.OrganizationExposure.PriorPeriodCarry);
        Assert.Equal(0.0015m, organization.OrganizationExposure.DisputeExposure);
        Assert.Equal(organization.OrganizationExposure.SettledAmount,
            employee1.EmployeeExposure.SettledAmount + employee2.EmployeeExposure.SettledAmount);
        Assert.Equal(organization.OrganizationExposure.CurrentOutstanding,
            employee1.EmployeeExposure.CurrentOutstanding + employee2.EmployeeExposure.CurrentOutstanding);
        Assert.Equal(organization.OrganizationExposure.PriorPeriodCarry,
            employee1.EmployeeExposure.PriorPeriodCarry + employee2.EmployeeExposure.PriorPeriodCarry);
        Assert.Equal(organization.OrganizationExposure.DisputeExposure,
            employee1.EmployeeExposure.DisputeExposure + employee2.EmployeeExposure.DisputeExposure);
        Assert.Equal(0.001m, employee1.EmployeeExposure.PriorPeriodCarry);
        Assert.Equal(0.001m, employee2.EmployeeExposure.PriorPeriodCarry);
        Assert.Single(employee1.Disputes);
        Assert.Empty(employee2.Disputes);

        var lateSettlement = BudgetSettlementStoreTests.CreateEvidence(data, carriedOwner,
            UsageCostStatus.Calculated, 0.0005m, "late-carried-settlement");
        Assert.Equal(BudgetSettlementDisposition.Settled, data.Store.Settle(lateSettlement).Disposition);
        var afterLateSettlement = data.Store.GetSnapshot("org-1", "employee-1", new BudgetPeriod(2026, 4));
        Assert.Equal(0m, afterLateSettlement.EmployeeExposure.PriorPeriodCarry);
        Assert.Equal(0.0015m, afterLateSettlement.EmployeeExposure.DisputeExposure);
        Assert.Single(afterLateSettlement.Disputes);
        Assert.Equal(0.0015m, afterLateSettlement.OrganizationExposure.DisputeExposure);
        Assert.True(afterLateSettlement.OrganizationSuspended);
        Assert.Single(data.Store.GetSnapshot("org-1", "employee-1", new BudgetPeriod(2026, 4)).Disputes);
        Assert.Equal(0.0005m, data.Store.FindByRequestId(carriedOwner.RequestId)!.AcceptedActual!.AuthoritativeTotal);
    }

    [Fact]
    public async Task ConflictingRequestIdentityRaceCannotTransferTheSingleOwnerCapability()
    {
        var data = new BudgetReservationStoreTestData();
        var baseRequest = data.CreateRequest();
        var requests = Enumerable.Range(0, 8).Select(index => index % 2 == 0 ? baseRequest : baseRequest with
        {
            Correlation = baseRequest.Correlation with { ExecutionId = Guid.NewGuid() }
        }).ToArray();
        using var ready = new CountdownEvent(requests.Length);
        using var start = new ManualResetEventSlim();
        var tasks = requests.Select(request => Task.Run(() =>
        {
            ready.Signal();
            start.Wait(TestContext.Current.CancellationToken);
            return data.Store.TryReserve(request);
        }, TestContext.Current.CancellationToken)).ToArray();

        Assert.True(ready.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        start.Set();
        var results = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Single(results, x => x.Created);
        Assert.Single(results, x => x.OwnerHandle is not null);
        Assert.Equal(requests.Length - 1, results.Count(x => x.Disposition is BudgetReservationDisposition.Conflict or BudgetReservationDisposition.DuplicateRequest));
        Assert.Equal(data.BoundAmount, data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period)
            .EmployeeExposure.CurrentOutstanding);
    }

    [Fact]
    public async Task ConcurrentDuplicateRequestCreatesExactlyOneOwnerCapability()
    {
        var data = new BudgetReservationStoreTestData();
        var request = data.CreateRequest();
        const int contenders = 6;
        using var ready = new CountdownEvent(contenders);
        using var start = new ManualResetEventSlim();
        var tasks = Enumerable.Range(0, contenders).Select(_ => Task.Run(() =>
        {
            ready.Signal();
            start.Wait(TestContext.Current.CancellationToken);
            return data.Store.TryReserve(request);
        }, TestContext.Current.CancellationToken)).ToArray();

        Assert.True(ready.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        start.Set();
        var results = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Single(results, x => x.Created);
        Assert.Single(results, x => x.OwnerHandle is not null);
        Assert.Equal(contenders - 1, results.Count(x => x.Disposition == BudgetReservationDisposition.DuplicateRequest));
        Assert.Single(data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period).Reservations);
    }

    [Fact]
    public async Task ConcurrentDispatchReturnsExactlyOneTransmitAuthorization()
    {
        var data = new BudgetReservationStoreTestData();
        var owner = Assert.IsType<BudgetReservationHandle>(data.Store.TryReserve(data.CreateRequest()).OwnerHandle);
        var evidence = data.CreateConsumption(owner);
        var admittedAt = data.Store.FindByRequestId(owner.RequestId)!.Correlation.AdmittedAtUtc;
        var consumed = data.Store.RecordAuthorizationConsumption(owner, evidence);
        Assert.True(consumed, $"admitted={admittedAt:O}; consumed={evidence.ConsumedAtUtc:O}; " +
            string.Join(" | ", data.Store.GetSnapshot("org-1", "employee-1",
                BudgetReservationStoreTestData.Period).Audit.Select(x => x.ReasonOrDisposition)));
        const int contenders = 6;
        using var ready = new CountdownEvent(contenders);
        using var start = new ManualResetEventSlim();
        var tasks = Enumerable.Range(0, contenders).Select(_ => Task.Run(() =>
        {
            ready.Signal();
            start.Wait(TestContext.Current.CancellationToken);
            return data.Store.AuthorizeFirstDispatch(owner);
        }, TestContext.Current.CancellationToken)).ToArray();

        Assert.True(ready.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        start.Set();
        var results = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Single(results, x => x.Disposition == DispatchDisposition.AuthorizedFirstDispatch && x.MayTransmit);
        Assert.All(results.Where(x => x.Disposition != DispatchDisposition.AuthorizedFirstDispatch), result => Assert.False(result.MayTransmit));
        Assert.Equal(BudgetReservationStatus.Dispatched, data.Store.FindByRequestId(owner.RequestId)!.Status);
    }

    [Fact]
    public void RejectedAprilAdmissionAdvancesWatermarkAndRollbackCannotReopenMarch()
    {
        var data = new BudgetReservationStoreTestData();
        var owner = Assert.IsType<BudgetReservationHandle>(data.Store.TryReserve(data.CreateRequest()).OwnerHandle);
        var aprilBoundary = new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero);
        data.Clock.SetUtcNow(aprilBoundary);

        var rejected = data.Store.TryReserve(data.CreateRequest(at: aprilBoundary));
        Assert.Equal(BudgetReservationDisposition.MissingPolicy, rejected.Disposition);
        Assert.Null(rejected.OwnerHandle);

        var rollback = aprilBoundary.AddTicks(-1);
        data.Clock.SetUtcNow(rollback);
        var reopened = data.Store.TryReserve(data.CreateRequest(at: rollback));
        Assert.Equal(BudgetReservationDisposition.OperationalFailure, reopened.Disposition);
        Assert.Null(reopened.OwnerHandle);
        var historical = data.Store.GetSnapshot("org-1", "employee-1", new BudgetPeriod(2026, 3));
        Assert.Equal(rollback, historical.WallClockObservedAtUtc);
        Assert.Equal(aprilBoundary, historical.FinancialTimeWatermarkUtc);
        Assert.Equal(data.BoundAmount, historical.EmployeeExposure.CurrentOutstanding);
        Assert.Equal(BudgetReservationStatus.Reserved, data.Store.FindByRequestId(owner.RequestId)!.Status);
    }

    [Fact]
    public void RequestedFutureSnapshotDoesNotAdvanceFinancialWatermark()
    {
        var data = new BudgetReservationStoreTestData(includeAprilPolicy: true);
        var owner = Assert.IsType<BudgetReservationHandle>(data.Store.TryReserve(data.CreateRequest()).OwnerHandle);

        var future = data.Store.GetSnapshot("org-1", "employee-1", new BudgetPeriod(2026, 4));

        Assert.Equal(BudgetReservationStoreTestData.InitialTime, future.WallClockObservedAtUtc);
        Assert.Equal(BudgetReservationStoreTestData.InitialTime, future.FinancialTimeWatermarkUtc);
        Assert.Equal(data.BoundAmount, future.EmployeeExposure.PriorPeriodCarry);
        Assert.Equal(BudgetReservationStoreTestData.Period,
            data.Store.FindByRequestId(owner.RequestId)!.OriginalPeriod);
    }

    [Fact]
    public void LaterPeriodAdmissionCannotBeReopenedAfterWallClockRollback()
    {
        var data = new BudgetReservationStoreTestData(includeAprilPolicy: true);
        var marchOwner = Assert.IsType<BudgetReservationHandle>(data.Store.TryReserve(data.CreateRequest()).OwnerHandle);
        var aprilBoundary = new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero);
        data.Clock.SetUtcNow(aprilBoundary);
        var aprilRequest = data.CreateRequest(at: aprilBoundary);
        var aprilOwner = Assert.IsType<BudgetReservationHandle>(data.Store.TryReserve(aprilRequest).OwnerHandle);

        data.Clock.SetUtcNow(aprilBoundary.AddTicks(-1));
        var rejected = data.Store.TryReserve(data.CreateRequest(at: data.Clock.GetUtcNow()));

        Assert.Equal(BudgetReservationDisposition.OperationalFailure, rejected.Disposition);
        Assert.Null(rejected.OwnerHandle);
        var april = data.Store.GetSnapshot("org-1", "employee-1", new BudgetPeriod(2026, 4));
        Assert.Equal(aprilBoundary.AddTicks(-1), april.WallClockObservedAtUtc);
        Assert.Equal(aprilBoundary, april.FinancialTimeWatermarkUtc);
        Assert.Equal(data.BoundAmount, april.EmployeeExposure.CurrentOutstanding);
        Assert.Equal(data.BoundAmount, april.EmployeeExposure.PriorPeriodCarry);
        Assert.Equal(BudgetReservationStatus.Reserved, data.Store.FindByRequestId(marchOwner.RequestId)!.Status);
        Assert.Equal(BudgetReservationStatus.Reserved, data.Store.FindByRequestId(aprilOwner.RequestId)!.Status);
    }

    [Fact]
    public void AuthorizationExpiryObservationCannotBeReversedToAuthorizeDispatch()
    {
        var data = new BudgetReservationStoreTestData();
        var owner = Assert.IsType<BudgetReservationHandle>(data.Store.TryReserve(data.CreateRequest()).OwnerHandle);
        var expiresAt = new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero);
        var consumption = data.CreateConsumption(owner, expires: expiresAt);
        Assert.True(data.Store.RecordAuthorizationConsumption(owner, consumption));

        data.Clock.SetUtcNow(expiresAt);
        var expiredAtBoundary = data.Store.AuthorizeFirstDispatch(owner);
        Assert.Equal(DispatchDisposition.AuthorizationExpired, expiredAtBoundary.Disposition);
        data.Clock.SetUtcNow(expiresAt.AddTicks(-1));
        var rollback = data.Store.AuthorizeFirstDispatch(owner);

        Assert.Equal(DispatchDisposition.OperationalFailure, rollback.Disposition);
        Assert.False(rollback.MayTransmit);
        var reservation = data.Store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(BudgetReservationStatus.Reserved, reservation.Status);
        Assert.Equal(data.BoundAmount, reservation.PriorPeriodCarry);
        Assert.Equal(expiresAt.AddTicks(-1), reservation.WallClockObservedAtUtc);
        Assert.Equal(expiresAt, reservation.FinancialTimeWatermarkUtc);
    }

    [Theory]
    [InlineData("before-reservation")]
    [InlineData("before-issuance")]
    [InlineData("future-consumption")]
    [InlineData("at-expiry")]
    public void InvalidConsumptionChronologyRetainsNoConsumption(string invalidCase)
    {
        var data = new BudgetReservationStoreTestData();
        var owner = Assert.IsType<BudgetReservationHandle>(data.Store.TryReserve(data.CreateRequest()).OwnerHandle);
        var now = data.Clock.GetUtcNow();
        var evidence = data.CreateConsumption(owner, issued: now.AddMinutes(-1), expires: now.AddMinutes(1));
        switch (invalidCase)
        {
            case "before-reservation": evidence = evidence with { ConsumedAtUtc = now.AddTicks(-1) }; break;
            case "before-issuance": evidence = evidence with { IssuedAtUtc = now.AddSeconds(1) }; break;
            case "future-consumption": evidence = evidence with { ConsumedAtUtc = now.AddTicks(1) }; break;
            case "at-expiry":
                evidence = evidence with { ExpiresAtUtc = now, ConsumedAtUtc = now };
                break;
            default: throw new ArgumentOutOfRangeException(nameof(invalidCase));
        }

        Assert.False(data.Store.RecordAuthorizationConsumption(owner, evidence));
        Assert.Null(data.Store.FindByRequestId(owner.RequestId)!.AuthorizationConsumption);
        Assert.Equal(data.BoundAmount, data.Store.GetSnapshot("org-1", "employee-1",
            BudgetReservationStoreTestData.Period).EmployeeExposure.CurrentOutstanding);
    }

    [Fact]
    public void ConsumptionAtAdmissionAndAfterAdmissionIsAcceptedButConflictingReplayIsNot()
    {
        var exact = new BudgetReservationStoreTestData();
        var exactOwner = Assert.IsType<BudgetReservationHandle>(exact.Store.TryReserve(exact.CreateRequest()).OwnerHandle);
        var exactEvidence = exact.CreateConsumption(exactOwner);
        Assert.Equal(exact.Store.FindByRequestId(exactOwner.RequestId)!.Correlation.AdmittedAtUtc,
            exactEvidence.ConsumedAtUtc);
        Assert.True(exact.Store.RecordAuthorizationConsumption(exactOwner, exactEvidence));
        Assert.False(exact.Store.RecordAuthorizationConsumption(exactOwner, exactEvidence with
        {
            ConsumedAtUtc = exactEvidence.ConsumedAtUtc.AddTicks(-1)
        }));
        Assert.Equal(exactEvidence, exact.Store.FindByRequestId(exactOwner.RequestId)!.AuthorizationConsumption);

        var later = new BudgetReservationStoreTestData();
        var laterOwner = Assert.IsType<BudgetReservationHandle>(later.Store.TryReserve(later.CreateRequest()).OwnerHandle);
        var admitted = later.Store.FindByRequestId(laterOwner.RequestId)!.Correlation.AdmittedAtUtc;
        later.Clock.Advance(TimeSpan.FromSeconds(1));
        var laterEvidence = later.CreateConsumption(laterOwner, consumed: admitted.AddSeconds(1));
        Assert.True(later.Store.RecordAuthorizationConsumption(laterOwner, laterEvidence));
    }

    [Theory]
    [InlineData("bound-rate")]
    [InlineData("bound-limit")]
    [InlineData("calculation-input")]
    [InlineData("verified-strategy")]
    [InlineData("verified-evidence")]
    [InlineData("output-limit")]
    [InlineData("attempt-limit")]
    [InlineData("bound-policy-evidence")]
    [InlineData("coverage-evidence")]
    [InlineData("requested-region")]
    [InlineData("execution")]
    [InlineData("assignment")]
    [InlineData("budget-policy-value")]
    public void SameRequestIdentityWithChangedFinancialProvenanceIsConflict(string change)
    {
        var data = new BudgetReservationStoreTestData();
        var original = data.CreateRequest();
        var owner = Assert.IsType<BudgetReservationHandle>(data.Store.TryReserve(original).OwnerHandle);
        var bound = original.MonetaryBound;
        var policy = original.BudgetPolicy;
        var correlation = original.Correlation;
        var replay = change switch
        {
            "bound-rate" => original with { MonetaryBound = bound with
                { Policy = bound.Policy with { MaximumInputPricePerMillionTokens = 2m } } },
            "bound-limit" => original with { MonetaryBound = bound with
                { Policy = bound.Policy with { MaximumSupportedOutputTokens = 501 } } },
            "calculation-input" => original with { MonetaryBound = bound with
                { CalculationInput = bound.CalculationInput with { MaximumAttempts = 2 } } },
            "verified-strategy" => original with { MonetaryBound = bound with
                { VerifiedInputAssessment = bound.VerifiedInputAssessment with { Strategy = "different-strategy" } } },
            "verified-evidence" => original with { MonetaryBound = bound with
                { VerifiedInputAssessment = bound.VerifiedInputAssessment with { EvidenceReference = "different-input-evidence" } } },
            "output-limit" => original with { MonetaryBound = bound with { EnforcedMaximumOutputTokens = 499 } },
            "attempt-limit" => original with { MonetaryBound = bound with { VerifiedMaximumAttempts = 2 } },
            "bound-policy-evidence" => original with { MonetaryBound = bound with { PolicyEvidenceIdentity = "different-bound-policy-evidence" } },
            "coverage-evidence" => original with { MonetaryBound = bound with { CoverageEvidenceReference = "different-coverage-evidence" } },
            "requested-region" => original with { Correlation = correlation with { RequestedRegion = "west" } },
            "execution" => original with { Correlation = correlation with { ExecutionId = Guid.NewGuid() } },
            "assignment" => original with { Correlation = correlation with { AssignmentId = Guid.NewGuid() } },
            "budget-policy-value" => original with { BudgetPolicy = policy with { OrganizationLimit = policy.OrganizationLimit + 0.001m } },
            _ => throw new ArgumentOutOfRangeException(nameof(change))
        };

        var conflict = data.Store.TryReserve(replay);
        Assert.Equal(BudgetReservationDisposition.Conflict, conflict.Disposition);
        Assert.Null(conflict.OwnerHandle);
        Assert.Equal(owner.ReservationId, conflict.ReservationId);
        Assert.Equal(original.MonetaryBound, data.Store.FindByRequestId(owner.RequestId)!.MonetaryBound);
        Assert.Equal(data.BoundAmount, data.Store.GetSnapshot("org-1", "employee-1",
            BudgetReservationStoreTestData.Period).EmployeeExposure.CurrentOutstanding);
    }

    [Fact]
    public void EquivalentReplayNormalizesInstantsAndTerminalTombstonePrecedesCurrentPolicy()
    {
        var data = new BudgetReservationStoreTestData();
        var original = data.CreateRequest();
        var owner = Assert.IsType<BudgetReservationHandle>(data.Store.TryReserve(original).OwnerHandle);
        var offset = TimeSpan.FromHours(-5);
        var replay = original with
        {
            Correlation = original.Correlation with
            {
                RequestOccurredAtUtc = original.Correlation.RequestOccurredAtUtc.ToOffset(offset),
                AdmittedAtUtc = original.Correlation.AdmittedAtUtc.ToOffset(offset)
            },
            MonetaryBound = original.MonetaryBound with
            {
                CalculationInput = original.MonetaryBound.CalculationInput with
                { RequestedAt = original.MonetaryBound.CalculationInput.RequestedAt.ToOffset(offset) }
            }
        };
        Assert.Equal(BudgetReservationDisposition.DuplicateRequest, data.Store.TryReserve(replay).Disposition);
        Assert.Equal(BudgetOperationDisposition.Succeeded,
            data.Store.ReleaseConfirmedNoDispatch(owner, "synthetic-no-send").Disposition);
        data.Clock.SetUtcNow(new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero));

        var terminalReplay = data.Store.TryReserve(original);

        Assert.Equal(BudgetReservationDisposition.DuplicateRequest, terminalReplay.Disposition);
        Assert.Null(terminalReplay.OwnerHandle);
        Assert.Equal(BudgetReservationStatus.Released, data.Store.FindByRequestId(owner.RequestId)!.Status);
    }

    [Theory]
    [InlineData("estimated-input")]
    [InlineData("missing-input-maximum")]
    [InlineData("invalid-input-status")]
    [InlineData("input-verification-flag")]
    [InlineData("output-verification-flag")]
    [InlineData("attempt-verification-flag")]
    [InlineData("request-identity")]
    [InlineData("policy-identity")]
    [InlineData("provider")]
    [InlineData("model")]
    [InlineData("tier")]
    [InlineData("currency")]
    [InlineData("negative-rate")]
    [InlineData("rate-precision")]
    [InlineData("rate-magnitude")]
    [InlineData("token-limit")]
    [InlineData("attempt-limit")]
    [InlineData("expired-policy")]
    [InlineData("future-policy")]
    [InlineData("approval")]
    [InlineData("coverage")]
    [InlineData("null-component")]
    [InlineData("negative-component")]
    [InlineData("zero-total")]
    [InlineData("component-mismatch")]
    [InlineData("component-overflow")]
    [InlineData("contradictory-rejection")]
    [InlineData("canonical-budget-policy")]
    public void MalformedBoundProvenanceIsRejectedWithoutOwnerOrExposure(string malformedCase)
    {
        var data = new BudgetReservationStoreTestData();
        var request = data.CreateRequest();
        var bound = request.MonetaryBound;
        var policy = bound.Policy;
        var input = bound.CalculationInput;
        var result = bound.CalculationResult;
        var malformed = malformedCase switch
        {
            "estimated-input" => request with { MonetaryBound = bound with
                { VerifiedInputAssessment = bound.VerifiedInputAssessment with
                    { Status = InputTokenBoundStatus.Estimated, MaximumInputTokens = null, EstimatedInputTokens = 500 } } },
            "missing-input-maximum" => request with { MonetaryBound = bound with
                { VerifiedInputAssessment = bound.VerifiedInputAssessment with { MaximumInputTokens = null } } },
            "invalid-input-status" => request with { MonetaryBound = bound with
                { VerifiedInputAssessment = bound.VerifiedInputAssessment with { Status = InputTokenBoundStatus.Invalid } } },
            "input-verification-flag" => request with { MonetaryBound = bound with
                { CalculationInput = input with { InputLimitVerified = false } } },
            "output-verification-flag" => request with { MonetaryBound = bound with
                { CalculationInput = input with { OutputLimitVerified = false } } },
            "attempt-verification-flag" => request with { MonetaryBound = bound with
                { CalculationInput = input with { AttemptLimitVerified = false } } },
            "request-identity" => request with { MonetaryBound = bound with
                { CalculationInput = input with { RequestId = Guid.NewGuid() } } },
            "policy-identity" => request with { MonetaryBound = bound with
                { CalculationResult = result with { PolicyId = Guid.NewGuid() } } },
            "provider" => request with { MonetaryBound = bound with
                { Policy = policy with { Provider = "other-provider" } } },
            "model" => request with { MonetaryBound = bound with
                { Policy = policy with { Model = "other-model" } } },
            "tier" => request with { MonetaryBound = bound with
                { Policy = policy with { RequestedProcessingTier = "other-tier" } } },
            "currency" => request with { MonetaryBound = bound with
                { Policy = policy with { Currency = "EUR" } } },
            "negative-rate" => request with { MonetaryBound = bound with
                { Policy = policy with { MaximumInputPricePerMillionTokens = -1m } } },
            "rate-precision" => request with { MonetaryBound = bound with
                { Policy = policy with { MaximumInputPricePerMillionTokens = 1.0000001m } } },
            "rate-magnitude" => request with { MonetaryBound = bound with
                { Policy = policy with { MaximumInputPricePerMillionTokens = 1_000_001m } } },
            "token-limit" => request with { MonetaryBound = bound with
                { Policy = policy with { MaximumSupportedInputTokens = 1_000_000_001 } } },
            "attempt-limit" => request with { MonetaryBound = bound with
                { Policy = policy with { MaximumSupportedAttempts = 101 } } },
            "expired-policy" => request with { MonetaryBound = bound with
                { Policy = policy with { ExpiresAt = BudgetReservationStoreTestData.InitialTime } } },
            "future-policy" => request with { MonetaryBound = bound with
                { Policy = policy with { EffectiveFrom = BudgetReservationStoreTestData.InitialTime.AddTicks(1) } } },
            "approval" => request with { MonetaryBound = bound with
                { Policy = policy with { ApprovalReference = " " } } },
            "coverage" => request with { MonetaryBound = bound with { CoverageEvidenceReference = " " } },
            "null-component" => request with { MonetaryBound = bound with
                { CalculationResult = result with { MaximumInputCost = null } } },
            "negative-component" => request with { MonetaryBound = bound with
                { CalculationResult = result with { MaximumInputCost = -0.001m } } },
            "zero-total" => request with { MonetaryBound = bound with
                { CalculationResult = result with { MaximumTotalCost = 0m }, ConservativeBoundAmount = 0m } },
            "component-mismatch" => request with { MonetaryBound = bound with
                { CalculationResult = result with { MaximumTotalCost = result.MaximumTotalCost + 0.001m } } },
            "component-overflow" => request with { MonetaryBound = bound with
                { CalculationResult = result with
                    { MaximumInputCost = decimal.MaxValue, MaximumOutputCost = decimal.MaxValue,
                      MaximumAdditionalCost = decimal.MaxValue, MaximumTotalCost = decimal.MaxValue } } },
            "contradictory-rejection" => request with { MonetaryBound = bound with
                { CalculationResult = result with { Reason = "bound rejected" } } },
            "canonical-budget-policy" => request with
                { BudgetPolicy = request.BudgetPolicy with { OrganizationLimit = request.BudgetPolicy.OrganizationLimit + 0.001m } },
            _ => throw new ArgumentOutOfRangeException(nameof(malformedCase))
        };

        var rejected = data.Store.TryReserve(malformed);

        Assert.False(rejected.Created);
        Assert.Null(rejected.OwnerHandle);
        Assert.Null(data.Store.FindByRequestId(request.Correlation.RequestId));
        var account = data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period);
        Assert.Equal(0m, account.OrganizationExposure.CurrentOutstanding);
        Assert.Equal(0m, account.EmployeeExposure.CurrentOutstanding);
        Assert.Empty(account.Reservations);
    }
}
