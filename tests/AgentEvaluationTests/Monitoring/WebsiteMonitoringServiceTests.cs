using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Organization.Application.Interfaces.Monitoring;
using Organization.Application.Security;
using Organization.Application.Services.Monitoring;
using Organization.Domain.Incidents;
using Organization.Domain.Resources;

namespace AgentEvaluationTests.Monitoring;

public sealed class WebsiteMonitoringServiceTests
{
    private static readonly DateTimeOffset InitialUtc = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private const string Revision = "0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public async Task MissingApprovedScopeDeniesExecutionWithoutProbe()
    {
        var fixture = Fixture(new ApprovedPilotResources(null));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken));

        Assert.Equal(0, fixture.Probe.CallCount);
    }

    [Theory]
    [InlineData("other-organization", "synthetic-website")]
    [InlineData("synthetic-organization", "other-website")]
    [InlineData("other-organization", "other-website")]
    public async Task OrganizationAndWebsiteMismatchDenyExecutionWithoutProbe(
        string organizationId, string websiteId)
    {
        var fixture = Fixture(new ApprovedPilotResources(new PilotResourceScope(
            organizationId, websiteId, "synthetic-repository", Revision,
            "synthetic-engineering", "synthetic-qa")));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken));

        Assert.Equal(0, fixture.Probe.CallCount);
    }

    [Fact]
    public async Task SingleCheckUsesExactApprovedAuthority()
    {
        var fixture = Fixture();
        fixture.Probe.Status = 200;

        var observation = await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, fixture.Probe.CallCount);
        Assert.Same(fixture.Approval, fixture.Probe.LastApproval);
        Assert.Equal(fixture.Approval.OrganizationId, observation.OrganizationId);
        Assert.Equal(fixture.Approval.WebsiteId, observation.WebsiteId);
    }

    [Theory]
    [InlineData(200, WebsiteObservationOutcome.Healthy, WebsiteObservationReason.SuccessfulResponse)]
    [InlineData(299, WebsiteObservationOutcome.Healthy, WebsiteObservationReason.SuccessfulResponse)]
    [InlineData(201, WebsiteObservationOutcome.Healthy, WebsiteObservationReason.SuccessfulResponse)]
    public async Task Http2xxBelowThresholdIsHealthy(int status, WebsiteObservationOutcome outcome, WebsiteObservationReason reason)
    {
        var fixture = Fixture();
        fixture.Probe.Status = status;

        var observation = await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(outcome, observation.Outcome);
        Assert.Equal(reason, observation.Reason);
    }

    [Fact]
    public async Task Http2xxAtThresholdIsHealthyAndAboveIsDegraded()
    {
        var fixture = Fixture();

        fixture.Probe.Handler = (_, _) =>
        {
            fixture.Clock.Advance(TimeSpan.FromSeconds(1));
            return Task.FromResult(200);
        };
        var atThreshold = await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);

        fixture.Probe.Handler = (_, _) =>
        {
            fixture.Clock.Advance(TimeSpan.FromSeconds(1) + TimeSpan.FromTicks(1));
            return Task.FromResult(200);
        };
        var aboveThreshold = await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(WebsiteObservationOutcome.Healthy, atThreshold.Outcome);
        Assert.Equal(WebsiteObservationOutcome.Degraded, aboveThreshold.Outcome);
        Assert.Equal(WebsiteObservationReason.SlowResponse, aboveThreshold.Reason);
    }

    [Theory]
    [InlineData(408, WebsiteObservationOutcome.Degraded, WebsiteObservationReason.RemoteTimeout)]
    [InlineData(429, WebsiteObservationOutcome.Degraded, WebsiteObservationReason.RemoteThrottling)]
    public async Task Http408And429AreClassified(int status, WebsiteObservationOutcome outcome, WebsiteObservationReason reason)
    {
        var fixture = Fixture();
        fixture.Probe.Status = status;

        var observation = await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(outcome, observation.Outcome);
        Assert.Equal(reason, observation.Reason);
    }

    [Theory]
    [InlineData(500)]
    [InlineData(503)]
    [InlineData(599)]
    public async Task Http5xxIsUnavailable(int status)
    {
        var fixture = Fixture();
        fixture.Probe.Status = status;

        var observation = await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(WebsiteObservationOutcome.Unavailable, observation.Outcome);
        Assert.Equal(WebsiteObservationReason.ServerError, observation.Reason);
    }

    [Theory]
    [InlineData(301)]
    [InlineData(404)]
    [InlineData(0)]
    [InlineData(600)]
    public async Task UnexpectedStatusIsInconclusive(int status)
    {
        var fixture = Fixture();
        fixture.Probe.Status = status;

        var observation = await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(WebsiteObservationOutcome.Inconclusive, observation.Outcome);
        Assert.Equal(WebsiteObservationReason.UnexpectedStatus, observation.Reason);
    }

    [Fact]
    public async Task TransportExceptionProducesInconclusiveObservation()
    {
        var fixture = Fixture();
        fixture.Probe.Exception = new HttpRequestException("synthetic transport failure");

        var observation = await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(WebsiteObservationOutcome.Inconclusive, observation.Outcome);
        Assert.Equal(WebsiteObservationReason.TransportFailure, observation.Reason);
        Assert.Null(observation.HttpStatusCode);
    }

    [Fact]
    public async Task DeadlineExpirationProducesUnavailableObservation()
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
    }

    [Fact]
    public async Task LateCompletionCannotPublishHealthyResultAfterDeadline()
    {
        var fixture = Fixture();
        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Probe.Handler = (_, _) => completion.Task;

        var check = fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);
        await fixture.Probe.Started.WaitAsync(TestContext.Current.CancellationToken);
        fixture.Clock.Advance(TimeSpan.FromSeconds(6));
        completion.TrySetResult(200);

        var observation = await check;

        Assert.Equal(WebsiteObservationOutcome.Unavailable, observation.Outcome);
        Assert.Null(fixture.Service.Latest?.HttpStatusCode);
    }

    [Fact]
    public async Task CallerCancellationBeforeCheckDoesNotPublishReplacement()
    {
        var fixture = Fixture();
        fixture.Probe.Status = 200;
        await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);
        var before = fixture.Service.Latest;
        using var source = new CancellationTokenSource();
        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            fixture.Service.CheckOnceAsync(source.Token));

        Assert.Same(before, fixture.Service.Latest);
    }

    [Fact]
    public async Task CallerCancellationDuringCheckDoesNotPublishReplacement()
    {
        var fixture = Fixture();
        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Probe.Handler = (_, cancellationToken) =>
        {
            cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
            return completion.Task;
        };
        using var source = new CancellationTokenSource();

        var check = fixture.Service.CheckOnceAsync(source.Token);
        await fixture.Probe.Started.WaitAsync(TestContext.Current.CancellationToken);
        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => check);
        Assert.Null(fixture.Service.Latest);
    }

    [Fact]
    public async Task CanceledCheckPreservesPreviouslyPublishedEvidence()
    {
        var fixture = Fixture();
        fixture.Probe.Status = 200;
        var previous = await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);

        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Probe.Handler = (_, cancellationToken) =>
        {
            cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
            return completion.Task;
        };
        using var source = new CancellationTokenSource();
        var check = fixture.Service.CheckOnceAsync(source.Token);
        await fixture.Probe.Started.WaitAsync(TestContext.Current.CancellationToken);
        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => check);
        Assert.Same(previous, fixture.Service.Latest);
    }

    [Fact]
    public async Task ConcurrentChecksCannotInvokeSecondProbe()
    {
        var fixture = Fixture();
        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Probe.Handler = (_, _) => completion.Task;

        var first = fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);
        await fixture.Probe.Started.WaitAsync(TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken));

        Assert.Equal(1, fixture.Probe.CallCount);
        completion.TrySetResult(200);
        await first;
    }

    [Fact]
    public async Task GateIsReleasedAfterCompletionCancellationAndUnexpectedException()
    {
        var fixture = Fixture();
        fixture.Probe.Status = 200;
        await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);

        fixture.Probe.Exception = new OperationCanceledException();
        using var source = new CancellationTokenSource();
        source.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Service.CheckOnceAsync(source.Token));

        fixture.Probe.Exception = new OperationCanceledException("synthetic probe cancellation");
        await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);

        fixture.Probe.Exception = new InvalidOperationException("unexpected synthetic failure");
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken));

        fixture.Probe.Exception = null;
        fixture.Probe.Status = 200;
        await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task GeneratedObservationIdsAreNonemptyAndDistinct()
    {
        var fixture = Fixture();
        fixture.Probe.Status = 200;

        var first = await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);
        var second = await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.NotEqual(Guid.Empty, first.ObservationId);
        Assert.NotEqual(Guid.Empty, second.ObservationId);
        Assert.NotEqual(first.ObservationId, second.ObservationId);
    }

    [Fact]
    public async Task TrustedIdentityAndUtcTimestampArePreserved()
    {
        var fixture = Fixture();
        fixture.Probe.Status = 200;

        var observation = await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(fixture.Approval.OrganizationId, observation.OrganizationId);
        Assert.Equal(fixture.Approval.WebsiteId, observation.WebsiteId);
        Assert.Equal(TimeSpan.Zero, observation.ObservedAtUtc.Offset);
        Assert.Equal(fixture.Clock.GetUtcNow(), observation.ObservedAtUtc);
    }

    [Fact]
    public async Task LatestIsReplacedOnlyByCompletedPublishableCheck()
    {
        var fixture = Fixture();
        fixture.Probe.Status = 200;
        var first = await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);
        Assert.Same(first, fixture.Service.Latest);

        fixture.Probe.Exception = new InvalidOperationException("propagated failure");
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken));
        Assert.Same(first, fixture.Service.Latest);

        fixture.Probe.Exception = null;
        fixture.Probe.Status = 503;
        var second = await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);
        Assert.Same(second, fixture.Service.Latest);
        Assert.NotSame(first, second);
    }

    [Fact]
    public async Task RawObservationDoesNotFabricateIncidentOrExecutionIdentity()
    {
        var fixture = Fixture();
        fixture.Probe.Status = 200;

        var observation = await fixture.Service.CheckOnceAsync(TestContext.Current.CancellationToken);
        var properties = typeof(WebsiteHealthObservation).GetProperties(BindingFlags.Instance | BindingFlags.Public);

        Assert.DoesNotContain(properties, property => property.Name.Contains("Incident", StringComparison.Ordinal));
        Assert.DoesNotContain(properties, property => property.Name.Contains("Execution", StringComparison.Ordinal));
        Assert.Equal(new[] { "ObservationId", "OrganizationId", "WebsiteId", "ObservedAtUtc", "Outcome", "Reason", "HttpStatusCode", "Elapsed" }, properties.Select(property => property.Name));
    }

    private static TestFixture Fixture(ApprovedPilotResources? resources = null)
    {
        var scope = new PilotResourceScope("synthetic-organization", "synthetic-website",
            "synthetic-repository", Revision, "synthetic-engineering", "synthetic-qa");
        var approval = new ApprovedWebsiteMonitoring(scope,
            new Uri("https://status.example.com/health"),
            TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(1));
        var clock = new MonitoringManualTimeProvider();
        var probe = new SyntheticWebsiteProbe();
        var service = new WebsiteMonitoringService(resources ?? new ApprovedPilotResources(scope), approval, probe, clock);
        return new TestFixture(scope, approval, probe, clock, service);
    }

    private sealed record TestFixture(
        PilotResourceScope Scope,
        ApprovedWebsiteMonitoring Approval,
        SyntheticWebsiteProbe Probe,
        MonitoringManualTimeProvider Clock,
        WebsiteMonitoringService Service);

    private sealed class SyntheticWebsiteProbe : IWebsiteHealthProbe
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task Started => _started.Task;
        internal Func<ApprovedWebsiteMonitoring, CancellationToken, Task<int>>? Handler { get; set; }
        internal Exception? Exception { get; set; }
        internal int Status { get; set; } = 200;
        internal int CallCount;
        internal ApprovedWebsiteMonitoring? LastApproval;

        public async Task<int> ReadStatusAsync(ApprovedWebsiteMonitoring approval, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref CallCount);
            LastApproval = approval;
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
        private readonly object _sync = new();
        private readonly List<MonitoringManualTimer> _timers = [];
        private long _ticks = InitialUtc.UtcTicks;

        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
        public override long GetTimestamp() => Interlocked.Read(ref _ticks);
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new MonitoringManualTimer(this, callback, state, dueTime, period);
            lock (_sync) { _timers.Add(timer); }
            return timer;
        }

        internal void Advance(TimeSpan amount)
        {
            Interlocked.Add(ref _ticks, amount.Ticks);
            MonitoringManualTimer[] timers;
            lock (_sync) { timers = _timers.ToArray(); }
            var now = GetUtcNow();
            foreach (var timer in timers) timer.FireIfDue(now);
        }

        private sealed class MonitoringManualTimer : ITimer
        {
            private readonly object _sync = new();
            private readonly MonitoringManualTimeProvider _owner;
            private readonly TimerCallback _callback;
            private readonly object? _state;
            private DateTimeOffset? _dueAt;
            private TimeSpan _period;
            private bool _disposed;

            internal MonitoringManualTimer(MonitoringManualTimeProvider owner, TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
            {
                _owner = owner;
                _callback = callback;
                _state = state;
                Change(dueTime, period);
            }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (_sync)
                {
                    if (_disposed) return false;
                    _period = period;
                    _dueAt = dueTime == Timeout.InfiniteTimeSpan ? null : _owner.GetUtcNow().Add(dueTime);
                    return true;
                }
            }

            public void Dispose() { lock (_sync) { _disposed = true; _dueAt = null; } }
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }

            internal void FireIfDue(DateTimeOffset now)
            {
                lock (_sync)
                {
                    if (_disposed || _dueAt is not DateTimeOffset dueAt || dueAt > now) return;
                    _dueAt = null;
                }
                _callback(_state);
            }
        }
    }
}
