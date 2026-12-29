using System;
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
using Organization.Application.Interfaces.Monitoring;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Application.Services.Incidents;
using Organization.Application.Services.Monitoring;
using Organization.Domain.Resources;

namespace AgentEvaluationTests.Monitoring;

public sealed class IncidentCorrelationCompositionTests
{
    private const string Revision = "0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public async Task SyntheticOpenAiDefaultCompositionIsFailClosedWithNoDispatch()
    {
        using var guard = new ExternalProviderRequestGuard();
        await using var factory = CreateOpenAiFactory(guard);

        AssertDefaultComposition(factory.Services);
        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task SyntheticOllamaDefaultCompositionIsFailClosedWithNoDispatch()
    {
        using var terminal = new SyntheticOllamaTerminalHandler((_, _) =>
            Task.FromResult(SyntheticOllamaResponses.Completion()));
        await using var factory = OllamaTestHost.Create(
            "Development",
            OllamaTestHost.LocalSettings(),
            terminal);

        AssertDefaultComposition(factory.Services);
        Assert.Equal(0, terminal.SendCount);
    }

    [Fact]
    public void ActivatedExtensionRegistersSingletonCorrelationAndDiagnosticReaders()
    {
        var approval = Approval();
        var clock = new CompositionTimeProvider();
        var services = new ServiceCollection();
        services.AddSingleton(new ApprovedPilotResources(ApprovalScope()));
        services.AddSingleton<TimeProvider>(clock);
        services.AddLogging();

        services.AddWebsiteMonitoring(approval);

        var probe = new SyntheticProbe();
        services.RemoveAll<IWebsiteHealthProbe>();
        services.AddSingleton<IWebsiteHealthProbe>(probe);

        using var provider = services.BuildServiceProvider();
        var correlation = provider.GetRequiredService<IncidentCorrelationService>();

        Assert.Same(correlation,
            provider.GetRequiredService<IncidentCorrelationService>());
        Assert.Same(correlation,
            provider.GetRequiredService<ICorrelatedIncidentEvidenceReader>());
        Assert.Same(correlation,
            provider.GetRequiredService<IWebsiteDiagnosticEvidenceReader>());
        Assert.Same(probe, provider.GetRequiredService<IWebsiteHealthProbe>());
    }

    [Fact]
    public async Task WebsiteMonitoringServicePublishesIntoActivatedCorrelationSingleton()
    {
        var approval = Approval();
        var clock = new CompositionTimeProvider();
        var probe = new SyntheticProbe { Status = 503 };
        var services = new ServiceCollection();
        services.AddSingleton(new ApprovedPilotResources(ApprovalScope()));
        services.AddSingleton<TimeProvider>(clock);
        services.AddLogging();
        services.AddWebsiteMonitoring(approval);
        services.RemoveAll<IWebsiteHealthProbe>();
        services.AddSingleton<IWebsiteHealthProbe>(probe);

        using var provider = services.BuildServiceProvider();
        var monitoring = provider.GetRequiredService<WebsiteMonitoringService>();
        var correlation = provider.GetRequiredService<IncidentCorrelationService>();

        var observation = await monitoring.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.Same(observation,
            correlation.GetRecentObservations().Single());
        Assert.Same(observation,
            correlation.ActiveIncident!.LatestObservation);
    }

    [Fact]
    public void MissingApprovalDoesNotRegisterMonitoringOrCorrelation()
    {
        var services = new ServiceCollection();

        services.AddWebsiteMonitoring(null);

        Assert.DoesNotContain(services,
            descriptor => descriptor.ServiceType == typeof(ApprovedWebsiteMonitoring));
        Assert.DoesNotContain(services,
            descriptor => descriptor.ServiceType == typeof(IWebsiteHealthProbe));
        Assert.DoesNotContain(services,
            descriptor => descriptor.ServiceType == typeof(IncidentCorrelationService));
        Assert.DoesNotContain(services,
            descriptor => descriptor.ServiceType == typeof(ICorrelatedIncidentEvidenceReader));
        Assert.DoesNotContain(services,
            descriptor => descriptor.ServiceType == typeof(IWebsiteDiagnosticEvidenceReader));
        Assert.DoesNotContain(services,
            descriptor => descriptor.ServiceType == typeof(WebsiteMonitoringService));
        Assert.DoesNotContain(services,
            descriptor => descriptor.ImplementationType == typeof(WebsiteMonitoringWorker));
    }

    [Fact]
    public void SyntheticProbeReplacesRealTransportBeforeHostedServiceStart()
    {
        var approval = Approval();
        var clock = new CompositionTimeProvider();
        var resources = new ApprovedPilotResources(ApprovalScope());
        var probe = new SyntheticProbe { Status = 200 };
        var services = new ServiceCollection();
        services.AddSingleton(resources);
        services.AddSingleton<TimeProvider>(clock);
        services.AddLogging();
        services.AddWebsiteMonitoring(approval);
        services.RemoveAll<IWebsiteHealthProbe>();
        services.AddSingleton<IWebsiteHealthProbe>(probe);

        using var provider = services.BuildServiceProvider();

        Assert.IsType<SyntheticProbe>(provider.GetRequiredService<IWebsiteHealthProbe>());
        Assert.Single(provider.GetServices<IHostedService>());
        Assert.IsType<WebsiteMonitoringWorker>(provider.GetServices<IHostedService>().Single());
        Assert.DoesNotContain(provider.GetServices<IHostedService>(),
            hosted => hosted.GetType().Name.Contains("Http", StringComparison.OrdinalIgnoreCase));
    }

    private static WebApplicationFactory<Program> CreateOpenAiFactory(
        ExternalProviderRequestGuard guard)
    {
        var settings = SyntheticIntegrationTestHost.CreateSettings();
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            SyntheticIntegrationTestHost.Configure(
                builder, "Production", settings, guard));
    }

    private static void AssertDefaultComposition(IServiceProvider services)
    {
        Assert.Null(services.GetRequiredService<ApprovedPilotResources>().Scope);
        Assert.Null(services.GetService<ApprovedWebsiteMonitoring>());
        Assert.Empty(services.GetServices<IWebsiteHealthProbe>());
        Assert.Empty(services.GetServices<IncidentCorrelationService>());
        Assert.Empty(services.GetServices<ICorrelatedIncidentEvidenceReader>());
        Assert.Empty(services.GetServices<IWebsiteDiagnosticEvidenceReader>());
        Assert.Empty(services.GetServices<WebsiteMonitoringService>());
        Assert.DoesNotContain(services.GetServices<IHostedService>(),
            hosted => hosted is WebsiteMonitoringWorker);

        var endpoints = services.GetService<EndpointDataSource>();
        if (endpoints is not null)
        {
            Assert.DoesNotContain(endpoints.Endpoints, endpoint =>
            {
                var route = (endpoint as RouteEndpoint)?.RoutePattern.RawText;
                if (string.Equals(route, "/test/workflows/incident", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                return endpoint.DisplayName?.Contains("monitor", StringComparison.OrdinalIgnoreCase) == true ||
                    endpoint.DisplayName?.Contains("incident", StringComparison.OrdinalIgnoreCase) == true ||
                    route?.Contains("monitor", StringComparison.OrdinalIgnoreCase) == true ||
                    route?.Contains("incident", StringComparison.OrdinalIgnoreCase) == true ||
                    route?.Contains("correlat", StringComparison.OrdinalIgnoreCase) == true ||
                    route?.Contains("claim", StringComparison.OrdinalIgnoreCase) == true;
            });
        }
    }

    private static PilotResourceScope ApprovalScope() => new(
        "synthetic-organization", "synthetic-website", "synthetic-repository",
        Revision, "synthetic-engineering", "synthetic-qa");

    private static ApprovedWebsiteMonitoring Approval()
    {
        var scope = ApprovalScope();
        return new ApprovedWebsiteMonitoring(scope,
            new Uri("https://status.example.com/health"),
            TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(1));
    }

    private sealed class SyntheticProbe : IWebsiteHealthProbe
    {
        internal int Status { get; set; } = 200;

        public Task<int> ReadStatusAsync(
            ApprovedWebsiteMonitoring approval,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Status);
        }
    }

    private sealed class CompositionTimeProvider : TimeProvider
    {
        private long _ticks = new DateTimeOffset(
            2026, 1, 1, 0, 0, 0, TimeSpan.Zero).UtcTicks;

        public override DateTimeOffset GetUtcNow() =>
            new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
        public override long GetTimestamp() => Interlocked.Read(ref _ticks);
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period) => new CompositionTimer();

        private sealed class CompositionTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
