using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Organization.Application.Interfaces.Monitoring;
using Organization.Application.Security;
using Organization.Application.Services.Incidents;
using Organization.Application.Services.Monitoring;
using Organization.Domain.Incidents;
using Organization.Domain.Resources;

namespace AgentEvaluationTests.Monitoring;

public sealed class MonitoringIncidentIntegrationTests
{
    private static readonly DateTimeOffset InitialUtc = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private const string Revision = "0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public async Task CompletedHealthCheckAutomaticallyReachesCorrelation()
    {
        var fixture = Fixture();

        var observation = await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.Same(observation, fixture.Service.Latest);
        Assert.Contains(fixture.Correlation.GetRecentObservations(), item => item.ObservationId == observation.ObservationId);
        Assert.Null(fixture.Correlation.ActiveIncident);
    }

    [Fact]
    public async Task HealthyResponseCreatesNoIncident()
    {
        var fixture = Fixture();
        fixture.Probe.Status = 200;

        await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.Null(fixture.Correlation.ActiveIncident);
    }

    [Fact]
    public async Task SlowSuccessfulResponseCreatesDegradedIncident()
    {
        var fixture = Fixture();
        fixture.Probe.Handler = (_, _) =>
        {
            fixture.Clock.Advance(TimeSpan.FromSeconds(2));
            return Task.FromResult(200);
        };

        await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(WebsiteObservationOutcome.Degraded,
            fixture.Correlation.ActiveIncident!.LatestObservation.Outcome);
        Assert.Equal(WebsiteObservationReason.SlowResponse,
            fixture.Correlation.ActiveIncident.LatestObservation.Reason);
    }

    [Fact]
    public async Task ServerErrorCreatesOrUpdatesUnavailableIncident()
    {
        var fixture = Fixture();
        fixture.Probe.Status = 503;

        await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);
        var first = fixture.Correlation.ActiveIncident;
        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(first!.IncidentId, fixture.Correlation.ActiveIncident!.IncidentId);
        Assert.Equal(WebsiteObservationOutcome.Unavailable,
            fixture.Correlation.ActiveIncident.LatestObservation.Outcome);
    }

    [Fact]
    public async Task TransportFailureProducesInconclusiveEvidence()
    {
        var fixture = Fixture();
        fixture.Probe.Exception = new HttpRequestException("synthetic transport failure");

        var observation = await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(WebsiteObservationOutcome.Inconclusive, observation.Outcome);
        Assert.Equal(WebsiteObservationReason.TransportFailure, observation.Reason);
        Assert.Null(fixture.Correlation.ActiveIncident);
    }

    [Fact]
    public async Task TimeoutProducesUnavailableObservation()
    {
        var fixture = Fixture();
        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Probe.Handler = (_, _) => completion.Task;

        var check = fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);
        await fixture.Probe.Started.WaitAsync(TestContext.Current.CancellationToken);
        fixture.Clock.Advance(TimeSpan.FromSeconds(5));
        completion.TrySetResult(200);

        var observation = await check;

        Assert.Equal(WebsiteObservationOutcome.Unavailable, observation.Outcome);
        Assert.Equal(WebsiteObservationReason.RequestTimeout, observation.Reason);
        Assert.Equal(observation.ObservationId,
            fixture.Correlation.ActiveIncident!.LatestObservation.ObservationId);
    }

    [Fact]
    public async Task SubsequentHealthyResponseRecordsRecovery()
    {
        var fixture = Fixture();
        fixture.Probe.Status = 503;
        await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        fixture.Probe.Status = 200;
        var healthy = await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(WebsiteObservationOutcome.Healthy, healthy.Outcome);
        Assert.Null(fixture.Correlation.ActiveIncident);
        Assert.Single(fixture.Correlation.GetRecoveredIncidents());
    }

    [Fact]
    public async Task CorrelationUsesExactObservationGeneratedByMonitoringService()
    {
        var fixture = Fixture();
        fixture.Probe.Status = 503;

        var observation = await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);
        var correlated = fixture.Correlation.GetRecentObservations().Single();

        Assert.Same(observation, correlated);
        Assert.Same(observation, fixture.Correlation.ActiveIncident!.LatestObservation);
        Assert.Equal(observation.ObservationId,
            (await fixture.Correlation.ReadLatestAsync(
                fixture.Approval.OrganizationId,
                fixture.Approval.WebsiteId,
                TestContext.Current.CancellationToken))!.ObservationId);
    }

    [Fact]
    public async Task CanceledAndFailedNonpublishableChecksPreserveExistingEvidence()
    {
        var fixture = Fixture();
        fixture.Probe.Status = 503;
        var previous = await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);

        fixture.Probe.Exception = new InvalidOperationException("synthetic failed check");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken));
        Assert.Same(previous, fixture.Service.Latest);
        Assert.Equal(previous.ObservationId,
            fixture.Correlation.ActiveIncident!.LatestObservation.ObservationId);

        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Probe.Exception = null;
        fixture.Probe.Handler = (_, cancellationToken) =>
        {
            cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
            return completion.Task;
        };
        using var source = new CancellationTokenSource();
        var canceledCheck = fixture.Service.CheckOnceAsync(source.Token);
        await fixture.Probe.Started.WaitAsync(TestContext.Current.CancellationToken);
        source.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceledCheck);
        Assert.Same(previous, fixture.Service.Latest);
        Assert.Equal(previous.ObservationId,
            fixture.Correlation.ActiveIncident.LatestObservation.ObservationId);
    }

    [Fact]
    public async Task PreviouslySupportedConstructorWithoutCorrelationRemainsCompatible()
    {
        var fixture = Fixture(includeCorrelation: false);
        fixture.Probe.Status = 200;

        var observation = await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(WebsiteObservationOutcome.Healthy, observation.Outcome);
        Assert.Same(observation, fixture.Service.Latest);
    }

    [Fact]
    public async Task NoActualNetworkOrProviderRequestOccurs()
    {
        var fixture = Fixture();
        fixture.Probe.Status = 200;

        await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, fixture.Probe.CallCount);
        Assert.Equal(0, fixture.Probe.RealTransportCount);
    }

    private static TestFixture Fixture(bool includeCorrelation = true)
    {
        var scope = new PilotResourceScope(
            "synthetic-organization", "synthetic-website", "synthetic-repository",
            Revision, "synthetic-engineering", "synthetic-qa");
        var resources = new ApprovedPilotResources(scope);
        var approval = new ApprovedWebsiteMonitoring(scope,
            new Uri("https://status.example.com/health"),
            TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(1));
        var clock = new MonitoringManualTimeProvider();
        var probe = new SyntheticWebsiteProbe();
        var correlation = new IncidentCorrelationService(resources, approval, clock);
        var service = new WebsiteMonitoringService(
            resources, approval, probe, clock,
            includeCorrelation ? correlation : null);
        return new TestFixture(scope, approval, probe, clock, correlation, service);
    }

    private sealed record TestFixture(
        PilotResourceScope Scope,
        ApprovedWebsiteMonitoring Approval,
        SyntheticWebsiteProbe Probe,
        MonitoringManualTimeProvider Clock,
        IncidentCorrelationService Correlation,
        WebsiteMonitoringService Service);

    private sealed class SyntheticWebsiteProbe : IWebsiteHealthProbe
    {
        private readonly TaskCompletionSource _started =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task Started => _started.Task;
        internal Func<ApprovedWebsiteMonitoring, CancellationToken, Task<int>>? Handler { get; set; }
        internal Exception? Exception { get; set; }
        internal int Status { get; set; } = 200;
        internal int CallCount;
        internal int RealTransportCount;

        public async Task<int> ReadStatusAsync(
            ApprovedWebsiteMonitoring approval,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref CallCount);
            _started.TrySetResult();

            if (Handler is not null)
            {
                return await Handler(approval, cancellationToken);
            }

            if (Exception is not null)
            {
                throw Exception;
            }

            return Status;
        }
    }

    private sealed class MonitoringManualTimeProvider : TimeProvider
    {
        private long _ticks = InitialUtc.UtcTicks;

        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
        public override long GetTimestamp() => Interlocked.Read(ref _ticks);
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            new MonitoringTimer();

        internal void Advance(TimeSpan amount) => Interlocked.Add(ref _ticks, amount.Ticks);

        private sealed class MonitoringTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
