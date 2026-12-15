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
        var replay = data.Store.AuthorizeFirstDispatch(owner);
        Assert.Equal(DispatchDisposition.AlreadyDispatched, replay.Disposition);
        Assert.False(replay.MayTransmit);

        var final = data.Store.FindByRequestId(owner.RequestId)!;
        Assert.Equal(BudgetReservationStatus.Dispatched, final.Status);
        Assert.Equal(data.BoundAmount, final.CurrentOutstanding);
        var rejectedDispatches = data.Store.GetSnapshot("org-1", "employee-1", BudgetReservationStoreTestData.Period)
            .Audit.Where(x => x.Kind == BudgetAuditEventKind.DispatchRejected).ToArray();
        Assert.Contains(rejectedDispatches, audit => audit.PreviousState == BudgetReservationStatus.Reserved &&
            audit.ResultingState == BudgetReservationStatus.Reserved);
        Assert.Contains(rejectedDispatches, audit => audit.PreviousState == BudgetReservationStatus.Dispatched &&
            audit.ResultingState == BudgetReservationStatus.Dispatched);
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
        Assert.True(data.Store.RecordAuthorizationConsumption(owner, data.CreateConsumption(owner)));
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
}
