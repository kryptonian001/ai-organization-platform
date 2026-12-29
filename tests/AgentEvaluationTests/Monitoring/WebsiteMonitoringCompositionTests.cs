using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AgentEvaluationTests.Infrastructure;
using Agents.WebAPI.Extensions;
using Agents.WebAPI.Monitoring;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Organization.Application.Interfaces.Monitoring;
using Organization.Application.Security;
using Organization.Application.Services.Monitoring;
using Organization.Domain.Resources;

namespace AgentEvaluationTests.Monitoring;

public sealed class WebsiteMonitoringCompositionTests
{
    private const string Revision = "0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public async Task OpenAiDefaultCompositionHasNoMonitoringActivationOrProviderDispatch()
    {
        using var guard = new ExternalProviderRequestGuard();
        await using var factory = CreateOpenAiFactory(guard);

        AssertDefaultDisabledComposition(factory.Services);
        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task OllamaDefaultCompositionHasNoMonitoringActivationOrProviderDispatch()
    {
        using var terminal = new SyntheticOllamaTerminalHandler((_, _) =>
            Task.FromResult(SyntheticOllamaResponses.Completion()));
        await using var factory = OllamaTestHost.Create(
            "Development",
            OllamaTestHost.LocalSettings(),
            terminal);

        AssertDefaultDisabledComposition(factory.Services);
        Assert.Equal(0, terminal.SendCount);
    }

    [Fact]
    public void MissingApprovalDoesNotRegisterMonitoringServices()
    {
        var services = new ServiceCollection();

        services.AddWebsiteMonitoring(null);

        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(ApprovedWebsiteMonitoring));
        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(IWebsiteHealthProbe));
        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(WebsiteMonitoringService));
        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(WebsiteMonitoringWorker));
    }

    [Fact]
    public void SyntheticApprovalRegistersSingletonServicesAndHostedWorker()
    {
        var approval = Approval();
        var services = new ServiceCollection();
        services.AddSingleton<ApprovedPilotResources>(new ApprovedPilotResources(approvalScope()));
        services.AddSingleton<TimeProvider>(new CompositionManualTimeProvider());
        services.AddLogging();

        services.AddWebsiteMonitoring(approval);

        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(ApprovedWebsiteMonitoring)
            && descriptor.Lifetime == ServiceLifetime.Singleton);
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(IWebsiteHealthProbe)
            && descriptor.Lifetime == ServiceLifetime.Singleton);
        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(WebsiteMonitoringService)
            && descriptor.Lifetime == ServiceLifetime.Singleton);
        Assert.Contains(services, descriptor => descriptor.ImplementationType == typeof(WebsiteMonitoringWorker)
            && descriptor.ServiceType == typeof(IHostedService));

        var probe = new SyntheticWorkerProbe();
        services.RemoveAll<IWebsiteHealthProbe>();
        services.AddSingleton<IWebsiteHealthProbe>(probe);
        using var provider = services.BuildServiceProvider();
        Assert.Same(approval, provider.GetRequiredService<ApprovedWebsiteMonitoring>());
        Assert.Same(probe, provider.GetRequiredService<IWebsiteHealthProbe>());
        Assert.Single(provider.GetServices<IHostedService>());
        Assert.IsType<WebsiteMonitoringWorker>(provider.GetServices<IHostedService>().Single());
    }

    [Fact]
    public async Task SequentialWorkerChecksDoNotOverlap()
    {
        var activation = CreateWorkerActivation();
        using var stopping = new CancellationTokenSource();

        var start = activation.Worker.StartAsync(stopping.Token);
        await activation.Probe.FirstStarted.Task.WaitAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, activation.Probe.CallCount);
        activation.Probe.CompleteFirst.TrySetResult(200);
        await activation.Clock.IntervalScheduled.Task.WaitAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, activation.Probe.CallCount);
        await activation.Worker.StopAsync(TestContext.Current.CancellationToken);
        await start;
    }

    [Fact]
    public async Task NextWorkerCheckIsDelayedUntilIntervalAfterCompletion()
    {
        var activation = CreateWorkerActivation();
        using var stopping = new CancellationTokenSource();

        var start = activation.Worker.StartAsync(stopping.Token);
        await activation.Probe.FirstStarted.Task.WaitAsync(TestContext.Current.CancellationToken);
        activation.Probe.CompleteFirst.TrySetResult(200);
        await activation.Clock.IntervalScheduled.Task.WaitAsync(TestContext.Current.CancellationToken);

        activation.Clock.Advance(activation.Approval.Interval - TimeSpan.FromTicks(1));
        Assert.Equal(1, activation.Probe.CallCount);
        activation.Clock.Advance(TimeSpan.FromTicks(1));
        await activation.Probe.SecondStarted.Task.WaitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, activation.Probe.CallCount);

        activation.Probe.CompleteSecond.TrySetResult(200);
        await activation.Worker.StopAsync(TestContext.Current.CancellationToken);
        await start;
    }

    [Fact]
    public async Task HostCancellationStopsFurtherMonitoring()
    {
        var activation = CreateWorkerActivation();
        using var stopping = new CancellationTokenSource();

        var start = activation.Worker.StartAsync(stopping.Token);
        await activation.Probe.FirstStarted.Task.WaitAsync(TestContext.Current.CancellationToken);
        activation.Probe.CompleteFirst.TrySetResult(200);
        await activation.Clock.IntervalScheduled.Task.WaitAsync(TestContext.Current.CancellationToken);

        stopping.Cancel();
        await activation.Worker.StopAsync(TestContext.Current.CancellationToken);
        activation.Clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(1, activation.Probe.CallCount);
        await start;
    }

    [Fact]
    public void SyntheticActivationReplacesRealTransportBeforeHostedServiceStarts()
    {
        var approval = Approval();
        var probe = new SyntheticWorkerProbe();
        var clock = new CompositionManualTimeProvider();
        var resources = new ApprovedPilotResources(approvalScope());
        var service = new WebsiteMonitoringService(resources, approval, probe, clock);

        var services = new ServiceCollection();
        services.AddSingleton(approval);
        services.AddSingleton(resources);
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton<IWebsiteHealthProbe>(probe);
        services.AddSingleton(service);
        services.AddSingleton<ILogger<WebsiteMonitoringWorker>>(NullLogger<WebsiteMonitoringWorker>.Instance);
        services.AddHostedService<WebsiteMonitoringWorker>();

        using var provider = services.BuildServiceProvider();
        Assert.IsType<SyntheticWorkerProbe>(provider.GetRequiredService<IWebsiteHealthProbe>());
        Assert.Single(provider.GetServices<IHostedService>());
        Assert.IsType<WebsiteMonitoringWorker>(provider.GetServices<IHostedService>().Single());
    }

    private static WebApplicationFactory<Program> CreateOpenAiFactory(ExternalProviderRequestGuard guard)
    {
        var settings = SyntheticIntegrationTestHost.CreateSettings();
        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
                SyntheticIntegrationTestHost.Configure(builder, "Production", settings, guard));
    }

    private static void AssertDefaultDisabledComposition(IServiceProvider services)
    {
        Assert.Null(services.GetService<ApprovedPilotResources>()!.Scope);
        Assert.Null(services.GetService<ApprovedWebsiteMonitoring>());
        Assert.Empty(services.GetServices<IWebsiteHealthProbe>());
        Assert.Empty(services.GetServices<WebsiteMonitoringService>());
        Assert.DoesNotContain(services.GetServices<IHostedService>(),
            hosted => hosted is WebsiteMonitoringWorker);

        var endpointSource = services.GetService<EndpointDataSource>();
        if (endpointSource is not null)
        {
            Assert.DoesNotContain(endpointSource.Endpoints, endpoint =>
                (endpoint.DisplayName?.Contains("monitor", StringComparison.OrdinalIgnoreCase) == true) ||
                (endpoint is RouteEndpoint route &&
                    (route.RoutePattern.RawText?.Contains("monitor", StringComparison.OrdinalIgnoreCase) == true ||
                     route.RoutePattern.RawText?.Contains("website", StringComparison.OrdinalIgnoreCase) == true)));
        }
    }

    private static PilotResourceScope approvalScope() => new(
        "synthetic-organization", "synthetic-website", "synthetic-repository", Revision,
        "synthetic-engineering", "synthetic-qa");

    private static ApprovedWebsiteMonitoring Approval()
    {
        var scope = approvalScope();
        return new ApprovedWebsiteMonitoring(scope,
            new Uri("https://status.example.com/health"),
            TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(1));
    }

    private static WorkerActivation CreateWorkerActivation()
    {
        var approval = Approval();
        var clock = new CompositionManualTimeProvider();
        var probe = new SyntheticWorkerProbe();
        var service = new WebsiteMonitoringService(
            new ApprovedPilotResources(approvalScope()), approval, probe, clock);
        var logger = NullLogger<WebsiteMonitoringWorker>.Instance;
        var worker = new WebsiteMonitoringWorker(service, approval, clock, logger);
        return new WorkerActivation(approval, clock, probe, worker);
    }

    private sealed record WorkerActivation(
        ApprovedWebsiteMonitoring Approval,
        CompositionManualTimeProvider Clock,
        SyntheticWorkerProbe Probe,
        WebsiteMonitoringWorker Worker);

    private sealed class SyntheticWorkerProbe : IWebsiteHealthProbe
    {
        internal TaskCompletionSource FirstStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource SecondStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<int> CompleteFirst { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<int> CompleteSecond { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int CallCount;

        public async Task<int> ReadStatusAsync(ApprovedWebsiteMonitoring approval, CancellationToken cancellationToken)
        {
            var count = Interlocked.Increment(ref CallCount);
            if (count == 1)
            {
                FirstStarted.TrySetResult();
                return await CompleteFirst.Task.WaitAsync(cancellationToken);
            }

            SecondStarted.TrySetResult();
            return await CompleteSecond.Task.WaitAsync(cancellationToken);
        }
    }

    private sealed class CompositionManualTimeProvider : TimeProvider
    {
        private readonly object _sync = new();
        private readonly List<CompositionManualTimer> _timers = [];
        private long _ticks = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).UtcTicks;
        internal TaskCompletionSource IntervalScheduled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
        public override long GetTimestamp() => Interlocked.Read(ref _ticks);
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new CompositionManualTimer(this, callback, state, dueTime, period);
            lock (_sync) { _timers.Add(timer); }
            if (dueTime == TimeSpan.FromMinutes(1))
            {
                IntervalScheduled.TrySetResult();
            }
            return timer;
        }

        internal void Advance(TimeSpan amount)
        {
            Interlocked.Add(ref _ticks, amount.Ticks);
            CompositionManualTimer[] timers;
            lock (_sync) { timers = _timers.ToArray(); }
            var now = GetUtcNow();
            foreach (var timer in timers) timer.FireIfDue(now);
        }

        private sealed class CompositionManualTimer : ITimer
        {
            private readonly object _sync = new();
            private readonly CompositionManualTimeProvider _owner;
            private readonly TimerCallback _callback;
            private readonly object? _state;
            private DateTimeOffset? _dueAt;
            private bool _disposed;

            internal CompositionManualTimer(CompositionManualTimeProvider owner, TimerCallback callback,
                object? state, TimeSpan dueTime, TimeSpan period)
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
