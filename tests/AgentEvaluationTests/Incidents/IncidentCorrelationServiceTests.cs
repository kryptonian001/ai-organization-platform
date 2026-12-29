using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Organization.Application.Security;
using Organization.Application.Services.Incidents;
using Organization.Domain.Incidents;
using Organization.Domain.Resources;

namespace AgentEvaluationTests.Incidents;

public sealed class IncidentCorrelationServiceTests
{
    private static readonly DateTimeOffset InitialUtc = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private const string Revision = "0123456789abcdef0123456789abcdef01234567";

    [Theory]
    [InlineData(WebsiteObservationOutcome.Healthy)]
    [InlineData(WebsiteObservationOutcome.Inconclusive)]
    public void HealthyAndInconclusiveWithoutIncidentCreateNoIncident(WebsiteObservationOutcome outcome)
    {
        var fixture = Fixture();

        fixture.Service.Record(CreateObservation(fixture, outcome: outcome), TestContext.Current.CancellationToken);

        Assert.Null(fixture.Service.ActiveIncident);
        Assert.Contains(fixture.Service.GetRecentObservations(),
            item => item.Outcome == outcome);
    }

    [Theory]
    [InlineData(WebsiteObservationOutcome.Degraded)]
    [InlineData(WebsiteObservationOutcome.Unavailable)]
    public void AdverseObservationCreatesIncident(WebsiteObservationOutcome outcome)
    {
        var fixture = Fixture();

        fixture.Service.Record(CreateObservation(fixture, outcome: outcome), TestContext.Current.CancellationToken);

        var incident = Assert.IsType<CorrelatedWebsiteIncident>(fixture.Service.ActiveIncident);
        Assert.NotEqual(Guid.Empty, incident.IncidentId);
        Assert.Equal(outcome, incident.LatestObservation.Outcome);
    }

    [Fact]
    public void RepeatedAndTransitioningAdverseObservationsPreserveIdentityAndFirstObservation()
    {
        var fixture = Fixture();
        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        var first = CreateObservation(fixture, outcome: WebsiteObservationOutcome.Degraded);
        fixture.Service.Record(first, TestContext.Current.CancellationToken);
        var incidentId = fixture.Service.ActiveIncident!.IncidentId;

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        fixture.Service.Record(CreateObservation(fixture, outcome: WebsiteObservationOutcome.Degraded), TestContext.Current.CancellationToken);
        Assert.Equal(incidentId, fixture.Service.ActiveIncident!.IncidentId);
        Assert.Same(first, fixture.Service.ActiveIncident!.FirstObservation);

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        fixture.Service.Record(CreateObservation(fixture, outcome: WebsiteObservationOutcome.Unavailable), TestContext.Current.CancellationToken);
        Assert.Equal(incidentId, fixture.Service.ActiveIncident!.IncidentId);

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        fixture.Service.Record(CreateObservation(fixture, outcome: WebsiteObservationOutcome.Degraded), TestContext.Current.CancellationToken);
        Assert.Equal(incidentId, fixture.Service.ActiveIncident!.IncidentId);
        Assert.Same(first, fixture.Service.ActiveIncident!.FirstObservation);
    }

    [Fact]
    public async Task InconclusiveRetainsIncidentAndPreventsAdmissionFreshEvidenceRestoresEligibility()
    {
        var fixture = Fixture();
        fixture.Service.Record(CreateObservation(fixture, outcome: WebsiteObservationOutcome.Degraded), TestContext.Current.CancellationToken);
        var incidentId = fixture.Service.ActiveIncident!.IncidentId;

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        fixture.Service.Record(CreateObservation(fixture, outcome: WebsiteObservationOutcome.Inconclusive), TestContext.Current.CancellationToken);
        Assert.Equal(incidentId, fixture.Service.ActiveIncident!.IncidentId);
        Assert.Null(await fixture.Service.ReadLatestAsync(Scope.OrganizationId, Scope.WebsiteId, TestContext.Current.CancellationToken));

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        var fresh = CreateObservation(fixture, outcome: WebsiteObservationOutcome.Unavailable);
        fixture.Service.Record(fresh, TestContext.Current.CancellationToken);
        var evidence = await fixture.Service.ReadLatestAsync(Scope.OrganizationId, Scope.WebsiteId, TestContext.Current.CancellationToken);
        Assert.NotNull(evidence);
        Assert.Equal(fresh.ObservationId, evidence.ObservationId);
        Assert.Equal(incidentId, evidence.IncidentId);
    }

    [Fact]
    public async Task HealthyRecoveryThenNewOutageGetsDistinctIdentity()
    {
        var fixture = Fixture();
        fixture.Service.Record(CreateObservation(fixture, outcome: WebsiteObservationOutcome.Degraded), TestContext.Current.CancellationToken);
        var firstIncident = fixture.Service.ActiveIncident!;

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        fixture.Service.Record(CreateObservation(fixture, outcome: WebsiteObservationOutcome.Healthy), TestContext.Current.CancellationToken);
        Assert.Null(fixture.Service.ActiveIncident);
        Assert.Null(await fixture.Service.ReadLatestAsync(Scope.OrganizationId, Scope.WebsiteId, TestContext.Current.CancellationToken));

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        fixture.Service.Record(CreateObservation(fixture, outcome: WebsiteObservationOutcome.Unavailable), TestContext.Current.CancellationToken);
        Assert.NotEqual(firstIncident.IncidentId, fixture.Service.ActiveIncident!.IncidentId);
        Assert.Single(fixture.Service.GetRecoveredIncidents());
        Assert.Null(fixture.Service.ActiveIncident.AdmittedExecutionId);
    }

    [Fact]
    public void ExactDuplicateProducesNoMutation()
    {
        var fixture = Fixture();
        var observation = CreateObservation(fixture, outcome: WebsiteObservationOutcome.Degraded);
        fixture.Service.Record(observation, TestContext.Current.CancellationToken);
        var incidentBefore = fixture.Service.ActiveIncident;
        var recoveredBefore = fixture.Service.GetRecoveredIncidents().ToArray();
        var recentBefore = fixture.Service.GetRecentObservations().ToArray();

        fixture.Service.Record(observation, TestContext.Current.CancellationToken);

        Assert.Same(incidentBefore, fixture.Service.ActiveIncident);
        Assert.Equal(recoveredBefore, fixture.Service.GetRecoveredIncidents());
        Assert.Equal(recentBefore, fixture.Service.GetRecentObservations());
    }

    [Fact]
    public void ConflictingAndDuplicateHealthyInconclusiveObservationsDoNotAlterLifecycle()
    {
        var fixture = Fixture();
        var adverse = CreateObservation(fixture, outcome: WebsiteObservationOutcome.Degraded);
        fixture.Service.Record(adverse, TestContext.Current.CancellationToken);

        Assert.Throws<InvalidOperationException>(() => fixture.Service.Record(adverse with
        {
            Outcome = WebsiteObservationOutcome.Unavailable,
            Reason = WebsiteObservationReason.ServerError,
            HttpStatusCode = 503
        }, TestContext.Current.CancellationToken));

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        var healthy = CreateObservation(fixture, outcome: WebsiteObservationOutcome.Healthy);
        fixture.Service.Record(healthy, TestContext.Current.CancellationToken);
        var recovered = fixture.Service.GetRecoveredIncidents().Single();
        fixture.Service.Record(healthy, TestContext.Current.CancellationToken);
        Assert.Single(fixture.Service.GetRecoveredIncidents());
        Assert.Equal(recovered, fixture.Service.GetRecoveredIncidents().Single());

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        var inconclusive = CreateObservation(fixture, outcome: WebsiteObservationOutcome.Inconclusive);
        fixture.Service.Record(inconclusive, TestContext.Current.CancellationToken);
        var count = fixture.Service.GetRecentObservations().Count;
        fixture.Service.Record(inconclusive, TestContext.Current.CancellationToken);
        Assert.Equal(count, fixture.Service.GetRecentObservations().Count);
        Assert.Null(fixture.Service.ActiveIncident);
    }

    [Fact]
    public void OlderEqualAndFutureObservationsAreRejected()
    {
        var fixture = Fixture();
        fixture.Service.Record(CreateObservation(fixture, outcome: WebsiteObservationOutcome.Degraded), TestContext.Current.CancellationToken);

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Throws<InvalidOperationException>(() => fixture.Service.Record(CreateObservation(fixture,
            observationId: Guid.NewGuid(), observedAt: InitialUtc), TestContext.Current.CancellationToken));

        var equal = fixture.Clock.GetUtcNow();
        fixture.Service.Record(CreateObservation(fixture, outcome: WebsiteObservationOutcome.Degraded, observedAt: equal), TestContext.Current.CancellationToken);
        Assert.Throws<InvalidOperationException>(() => fixture.Service.Record(CreateObservation(fixture,
            observationId: Guid.NewGuid(), observedAt: equal), TestContext.Current.CancellationToken));

        Assert.Throws<InvalidOperationException>(() => fixture.Service.Record(CreateObservation(fixture,
            observationId: Guid.NewGuid(), observedAt: fixture.Clock.GetUtcNow().AddTicks(1)), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void EvictedReplayRemainsRejectedByWatermark()
    {
        var fixture = Fixture();
        fixture.Clock.Advance(TimeSpan.FromTicks(1));
        var replay = CreateObservation(fixture, outcome: WebsiteObservationOutcome.Degraded);

        for (var index = 0; index < IncidentCorrelationService.RecentObservationCapacity + 1; index++)
        {
            fixture.Clock.Advance(TimeSpan.FromTicks(1));
            fixture.Service.Record(CreateObservation(fixture,
                observationId: Guid.NewGuid(), outcome: WebsiteObservationOutcome.Degraded), TestContext.Current.CancellationToken);
        }

        Assert.Throws<InvalidOperationException>(() => fixture.Service.Record(replay, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void InvalidScopeIdentityTimestampElapsedEnumAndEvidenceShapesAreRejected()
    {
        var fixture = Fixture();
        var valid = CreateObservation(fixture);

        Assert.Throws<InvalidOperationException>(() => fixture.Service.Record(valid with { OrganizationId = "other" }, TestContext.Current.CancellationToken));
        Assert.Throws<InvalidOperationException>(() => fixture.Service.Record(valid with { WebsiteId = "other" }, TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentException>(() => fixture.Service.Record(valid with { ObservationId = Guid.Empty }, TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentException>(() => fixture.Service.Record(valid with { ObservedAtUtc = default }, TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentException>(() => fixture.Service.Record(valid with { ObservedAtUtc = valid.ObservedAtUtc.ToOffset(TimeSpan.FromHours(1)) }, TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentException>(() => fixture.Service.Record(valid with { Elapsed = TimeSpan.FromTicks(-1) }, TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentException>(() => fixture.Service.Record(valid with { Outcome = (WebsiteObservationOutcome)999 }, TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentException>(() => fixture.Service.Record(valid with { Reason = (WebsiteObservationReason)999 }, TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentException>(() => fixture.Service.Record(valid with { Reason = WebsiteObservationReason.SuccessfulResponse, HttpStatusCode = 503 }, TestContext.Current.CancellationToken));
        Assert.Throws<InvalidOperationException>(() => fixture.Service.Record(valid with { ObservedAtUtc = fixture.Clock.GetUtcNow().AddMinutes(1) }, TestContext.Current.CancellationToken));
    }

    public static IEnumerable<object[]> ValidEvidenceShapes()
    {
        yield return [WebsiteObservationOutcome.Healthy, WebsiteObservationReason.SuccessfulResponse, 200];
        yield return [WebsiteObservationOutcome.Degraded, WebsiteObservationReason.SlowResponse, 299];
        yield return [WebsiteObservationOutcome.Degraded, WebsiteObservationReason.RemoteTimeout, 408];
        yield return [WebsiteObservationOutcome.Degraded, WebsiteObservationReason.RemoteThrottling, 429];
        yield return [WebsiteObservationOutcome.Unavailable, WebsiteObservationReason.ServerError, 500];
        yield return [WebsiteObservationOutcome.Unavailable, WebsiteObservationReason.RequestTimeout, null];
        yield return [WebsiteObservationOutcome.Inconclusive, WebsiteObservationReason.TransportFailure, null];
        yield return [WebsiteObservationOutcome.Inconclusive, WebsiteObservationReason.UnexpectedStatus, 404];
    }

    [Theory]
    [MemberData(nameof(ValidEvidenceShapes))]
    public void AllValidOutcomeReasonStatusCombinationsAreAccepted(
        WebsiteObservationOutcome outcome,
        WebsiteObservationReason reason,
        int? status)
    {
        var fixture = Fixture();
        var observation = CreateObservation(fixture, outcome: outcome, reason: reason,
            status: reason == WebsiteObservationReason.RequestTimeout ? null : status);

        fixture.Service.Record(observation, TestContext.Current.CancellationToken);

        Assert.Contains(fixture.Service.GetRecentObservations(), item => item.ObservationId == observation.ObservationId);
    }

    [Fact]
    public async Task ReaderPreservesOriginalMonitoringIdentityAndIdentifiers()
    {
        var fixture = Fixture();
        var observation = CreateObservation(fixture, outcome: WebsiteObservationOutcome.Degraded,
            reason: WebsiteObservationReason.SlowResponse, status: 200);
        fixture.Service.Record(observation, TestContext.Current.CancellationToken);

        var evidence = await fixture.Service.ReadLatestAsync(Scope.OrganizationId, Scope.WebsiteId, TestContext.Current.CancellationToken);

        Assert.NotNull(evidence);
        Assert.Equal(observation.ObservationId, evidence.ObservationId);
        Assert.Equal(observation.ObservedAtUtc, evidence.ObservedAtUtc);
        Assert.Equal(observation.Outcome, evidence.Outcome);
        Assert.Equal(observation.OrganizationId, evidence.OrganizationId);
        Assert.Equal(observation.WebsiteId, evidence.WebsiteId);
    }

    [Fact]
    public async Task StaleRecoveredAndInconclusiveIncidentsProvideNoActionableEvidence()
    {
        var fixture = Fixture();
        fixture.Service.Record(CreateObservation(fixture, outcome: WebsiteObservationOutcome.Degraded), TestContext.Current.CancellationToken);

        fixture.Clock.Advance(fixture.Approval.Interval + fixture.Approval.Timeout + TimeSpan.FromTicks(1));
        Assert.Null(await fixture.Service.ReadLatestAsync(Scope.OrganizationId, Scope.WebsiteId, TestContext.Current.CancellationToken));

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        fixture.Service.Record(CreateObservation(fixture, outcome: WebsiteObservationOutcome.Healthy), TestContext.Current.CancellationToken);
        Assert.Null(await fixture.Service.ReadLatestAsync(Scope.OrganizationId, Scope.WebsiteId, TestContext.Current.CancellationToken));

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        fixture.Service.Record(CreateObservation(fixture, outcome: WebsiteObservationOutcome.Degraded), TestContext.Current.CancellationToken);
        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        fixture.Service.Record(CreateObservation(fixture, outcome: WebsiteObservationOutcome.Inconclusive), TestContext.Current.CancellationToken);
        Assert.Null(await fixture.Service.ReadLatestAsync(Scope.OrganizationId, Scope.WebsiteId, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task FreshnessBoundaryAtAndBeyondIntervalPlusTimeoutIsEnforced()
    {
        var fixture = Fixture();
        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        var boundary = fixture.Clock.GetUtcNow();
        var observation = CreateObservation(fixture, outcome: WebsiteObservationOutcome.Degraded, observedAt: boundary);
        fixture.Service.Record(observation, TestContext.Current.CancellationToken);

        fixture.Clock.Advance(fixture.Approval.Interval + fixture.Approval.Timeout);
        var evidence = await fixture.Service.ReadLatestAsync(
            Scope.OrganizationId, Scope.WebsiteId, TestContext.Current.CancellationToken);
        Assert.NotNull(evidence);
        Assert.Equal(observation.ObservationId, evidence.ObservationId);

        fixture.Clock.Advance(TimeSpan.FromTicks(1));
        Assert.Null(await fixture.Service.ReadLatestAsync(
            Scope.OrganizationId, Scope.WebsiteId, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void CancellationLeavesStateUnchanged()
    {
        var fixture = Fixture();
        using var source = new CancellationTokenSource();
        source.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => fixture.Service.Record(CreateObservation(fixture), source.Token));
        Assert.Null(fixture.Service.ActiveIncident);
        Assert.Empty(fixture.Service.GetRecentObservations());
    }

    [Fact]
    public void RetentionLimitsAndSnapshotIsolationAreEnforced()
    {
        var fixture = Fixture();
        for (var index = 0; index < IncidentCorrelationService.RecentObservationCapacity + 8; index++)
        {
            fixture.Clock.Advance(TimeSpan.FromTicks(1));
            fixture.Service.Record(CreateObservation(fixture,
                observationId: Guid.NewGuid(), outcome: WebsiteObservationOutcome.Degraded), TestContext.Current.CancellationToken);
        }

        Assert.Equal(IncidentCorrelationService.RecentObservationCapacity, fixture.Service.GetRecentObservations().Count);

        for (var index = 0; index < IncidentCorrelationService.RecoveredIncidentCapacity + 3; index++)
        {
            fixture.Clock.Advance(TimeSpan.FromTicks(1));
            fixture.Service.Record(CreateObservation(fixture, outcome: WebsiteObservationOutcome.Healthy), TestContext.Current.CancellationToken);
            fixture.Clock.Advance(TimeSpan.FromTicks(1));
            fixture.Service.Record(CreateObservation(fixture, outcome: WebsiteObservationOutcome.Degraded), TestContext.Current.CancellationToken);
        }

        var recoveredSnapshot = fixture.Service.GetRecoveredIncidents().ToArray();
        Assert.True(recoveredSnapshot.Length <= IncidentCorrelationService.RecoveredIncidentCapacity);

        var observations = fixture.Service.GetRecentObservations().ToArray();
        if (observations.Length > 0)
        {
            var originalId = observations[0].ObservationId;
            observations[0] = observations[0] with { ObservationId = Guid.NewGuid() };
            Assert.Equal(originalId, fixture.Service.GetRecentObservations()[0].ObservationId);
        }

        if (recoveredSnapshot.Length > 0)
        {
            var originalId = recoveredSnapshot[0].IncidentId;
            recoveredSnapshot[0] = recoveredSnapshot[0] with { IncidentId = Guid.NewGuid() };
            Assert.Equal(originalId, fixture.Service.GetRecoveredIncidents()[0].IncidentId);
        }
    }

    [Fact]
    public async Task ConcurrentClaimAllowsExactlyOneExecutionAndClaimRequiresExactEvidence()
    {
        var fixture = Fixture();
        var observation = CreateObservation(fixture, outcome: WebsiteObservationOutcome.Degraded);
        fixture.Service.Record(observation, TestContext.Current.CancellationToken);
        var evidence = await fixture.Service.ReadLatestAsync(Scope.OrganizationId, Scope.WebsiteId, TestContext.Current.CancellationToken);
        Assert.NotNull(evidence);

        var results = await Task.WhenAll(
            Task.Run(() => fixture.Service.TryClaimIncident(evidence, Guid.NewGuid(), TestContext.Current.CancellationToken)),
            Task.Run(() => fixture.Service.TryClaimIncident(evidence, Guid.NewGuid(), TestContext.Current.CancellationToken)));
        Assert.Equal(1, results.Count(result => result));

        Assert.Throws<ArgumentException>(() => fixture.Service.TryClaimIncident(evidence, Guid.Empty, TestContext.Current.CancellationToken));
        Assert.False(fixture.Service.TryClaimIncident(evidence with { ObservationId = Guid.NewGuid() }, Guid.NewGuid(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task NewerObservationRecoveryInconclusiveAndExpiryDenyPreviousClaim()
    {
        await NewerEvidenceDeniesClaim(WebsiteObservationOutcome.Degraded);
        await NewerEvidenceDeniesClaim(WebsiteObservationOutcome.Healthy);
        await NewerEvidenceDeniesClaim(WebsiteObservationOutcome.Inconclusive);

        var fixture = Fixture();
        fixture.Service.Record(CreateObservation(fixture, outcome: WebsiteObservationOutcome.Degraded), TestContext.Current.CancellationToken);
        var evidence = await fixture.Service.ReadLatestAsync(Scope.OrganizationId, Scope.WebsiteId, TestContext.Current.CancellationToken);
        Assert.NotNull(evidence);
        fixture.Clock.Advance(fixture.Approval.Interval + fixture.Approval.Timeout + TimeSpan.FromTicks(1));
        Assert.False(fixture.Service.TryClaimIncident(evidence, Guid.NewGuid(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ExistingClaimPersistsThroughSubsequentObservationsAndRecoveryCreatesNoWorkApproval()
    {
        var fixture = Fixture();
        fixture.Service.Record(CreateObservation(fixture, outcome: WebsiteObservationOutcome.Degraded), TestContext.Current.CancellationToken);
        var evidence = await fixture.Service.ReadLatestAsync(Scope.OrganizationId, Scope.WebsiteId, TestContext.Current.CancellationToken);
        var executionId = Guid.NewGuid();
        Assert.True(fixture.Service.TryClaimIncident(evidence!, executionId, TestContext.Current.CancellationToken));

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        fixture.Service.Record(CreateObservation(fixture, outcome: WebsiteObservationOutcome.Unavailable), TestContext.Current.CancellationToken);
        Assert.Equal(executionId, fixture.Service.ActiveIncident!.AdmittedExecutionId);

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        fixture.Service.Record(CreateObservation(fixture, outcome: WebsiteObservationOutcome.Healthy), TestContext.Current.CancellationToken);
        Assert.Null(fixture.Service.ActiveIncident);
        Assert.All(fixture.Service.GetRecoveredIncidents(), incident => Assert.True(incident.AdmittedExecutionId == executionId));
    }

    private async Task NewerEvidenceDeniesClaim(WebsiteObservationOutcome outcome)
    {
        var fixture = Fixture();
        fixture.Service.Record(CreateObservation(fixture, outcome: WebsiteObservationOutcome.Degraded), TestContext.Current.CancellationToken);
        var evidence = await fixture.Service.ReadLatestAsync(Scope.OrganizationId, Scope.WebsiteId, TestContext.Current.CancellationToken);
        Assert.NotNull(evidence);

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        fixture.Service.Record(CreateObservation(fixture, outcome: outcome), TestContext.Current.CancellationToken);
        Assert.False(fixture.Service.TryClaimIncident(evidence, Guid.NewGuid(), TestContext.Current.CancellationToken));
    }

    private static readonly PilotResourceScope Scope = new(
        "synthetic-organization", "synthetic-website", "synthetic-repository",
        Revision, "synthetic-engineering", "synthetic-qa");

    private static TestFixture Fixture()
    {
        var resources = new ApprovedPilotResources(Scope);
        var approval = new ApprovedWebsiteMonitoring(Scope,
            new Uri("https://status.example.com/health"),
            TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(1));
        var clock = new ManualTimeProvider();
        return new TestFixture(resources, approval, clock,
            new IncidentCorrelationService(resources, approval, clock));
    }

    private static WebsiteHealthObservation CreateObservation(
        TestFixture fixture,
        Guid? observationId = null,
        WebsiteObservationOutcome outcome = WebsiteObservationOutcome.Degraded,
        WebsiteObservationReason? reason = null,
        int? status = null,
        DateTimeOffset? observedAt = null)
    {
        var shape = (outcome, reason);
        var resolvedReason = reason ?? outcome switch
        {
            WebsiteObservationOutcome.Healthy => WebsiteObservationReason.SuccessfulResponse,
            WebsiteObservationOutcome.Degraded => WebsiteObservationReason.SlowResponse,
            WebsiteObservationOutcome.Unavailable => WebsiteObservationReason.ServerError,
            _ => WebsiteObservationReason.TransportFailure
        };
        int? resolvedStatus;
        if (outcome == WebsiteObservationOutcome.Unavailable &&
            reason == WebsiteObservationReason.RequestTimeout)
        {
            resolvedStatus = null;
        }
        else
        {
            resolvedStatus = status ?? outcome switch
            {
                WebsiteObservationOutcome.Healthy => 200,
                WebsiteObservationOutcome.Degraded => 200,
                WebsiteObservationOutcome.Unavailable => 503,
                _ => null
            };
        }
        return new WebsiteHealthObservation(
            observationId ?? Guid.NewGuid(), Scope.OrganizationId, Scope.WebsiteId,
            observedAt ?? fixture.Clock.GetUtcNow(), outcome, resolvedReason,
            resolvedStatus, TimeSpan.FromMilliseconds(10));
    }

    private sealed record TestFixture(
        ApprovedPilotResources Resources,
        ApprovedWebsiteMonitoring Approval,
        ManualTimeProvider Clock,
        IncidentCorrelationService Service);

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _ticks = InitialUtc.UtcTicks;

        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
        public override long GetTimestamp() => Interlocked.Read(ref _ticks);
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            new NoopTimer();

        internal void Advance(TimeSpan amount) => Interlocked.Add(ref _ticks, amount.Ticks);

        private sealed class NoopTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
