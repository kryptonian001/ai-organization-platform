using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AgentEvaluationTests.Security;
using Agents.WebAPI.Security;
using Microsoft.Extensions.DependencyInjection;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Runtime;
using Organization.Application.Security;
using Organization.Application.Services.Assessment;
using Organization.Application.Services.Incidents;
using Organization.Application.Services.Security;
using Organization.Contracts.Runtime;
using Organization.Domain.Executions;
using Organization.Domain.Incidents;

namespace AgentEvaluationTests.Incidents;

public sealed class CorrelatedIncidentAdmissionTests
{
    [Fact]
    public async Task ValidTrustedRunningExecutionIsAdmittedAndPinned()
    {
        await using var host = IncidentPilotApplicationHost.Create();
        var fixture = CreateFixture(host);
        fixture.Correlation.Record(DegradedObservation(fixture.Clock), TestContext.Current.CancellationToken);
        var executionId = StartRunning(host);

        var triage = await fixture.Coordinator.AdmitAsync(
            executionId, Origin(), TestContext.Current.CancellationToken);

        Assert.Equal(IncidentSeverity.Medium, triage.Severity);
        var pinned = fixture.Coordinator.FindObservation(executionId);
        Assert.NotNull(pinned);
        Assert.Equal(fixture.Correlation.ActiveIncident!.IncidentId, pinned.IncidentId);
        Assert.Equal(fixture.Correlation.ActiveIncident.LatestObservation.ObservationId, pinned.ObservationId);
        Assert.Equal(0, host.ModelCalls.Values.Sum());
    }

    [Fact]
    public async Task RepeatedExecutionAndDifferentObservationCannotClaimIncidentTwice()
    {
        await using var host = IncidentPilotApplicationHost.Create();
        var fixture = CreateFixture(host);
        fixture.Correlation.Record(DegradedObservation(fixture.Clock), TestContext.Current.CancellationToken);

        var firstId = StartRunning(host);
        await fixture.Coordinator.AdmitAsync(firstId, Origin(), TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Coordinator.AdmitAsync(firstId, Origin(), TestContext.Current.CancellationToken));

        CloseFailed(host, firstId);
        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        fixture.Correlation.Record(UnavailableObservation(fixture.Clock), TestContext.Current.CancellationToken);
        var secondId = StartRunning(host);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Coordinator.AdmitAsync(secondId, Origin(), TestContext.Current.CancellationToken));
        Assert.Equal("Correlated incident admission denied.", exception.Message);
        Assert.Null(fixture.Coordinator.FindObservation(secondId));
        Assert.Equal(0, host.ModelCalls.Values.Sum());
    }

    [Fact]
    public async Task RejectedAdmissionCreatesNoBinding()
    {
        await using var host = IncidentPilotApplicationHost.Create();
        var fixture = CreateFixture(host);
        fixture.Correlation.Record(HealthyObservation(fixture.Clock), TestContext.Current.CancellationToken);
        var executionId = StartRunning(host);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Coordinator.AdmitAsync(executionId, Origin(), TestContext.Current.CancellationToken));

        Assert.Null(fixture.Coordinator.FindObservation(executionId));
    }

    [Fact]
    public async Task RecoveryOrEvidenceChangeBetweenReadAndClaimDeniesStaleAdmission()
    {
        await using var host = IncidentPilotApplicationHost.Create();
        var fixture = CreateFixture(host);
        fixture.Correlation.Record(DegradedObservation(fixture.Clock), TestContext.Current.CancellationToken);

        var recoveryReader = new ChangeBeforeClaimReader(fixture.Correlation, () =>
        {
            fixture.Clock.Advance(TimeSpan.FromSeconds(1));
            fixture.Correlation.Record(HealthyObservation(fixture.Clock), TestContext.Current.CancellationToken);
        });
        var changingCoordinator = CreateCoordinator(host, recoveryReader);
        var executionId = StartRunning(host);

        var recoveryException = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            changingCoordinator.AdmitAsync(executionId, Origin(), TestContext.Current.CancellationToken));
        Assert.Equal("Correlated incident admission denied.", recoveryException.Message);
        Assert.Null(changingCoordinator.FindObservation(executionId));
        CloseFailed(host, executionId);

        var evidenceFixture = CreateFixture(host);
        evidenceFixture.Correlation.Record(DegradedObservation(evidenceFixture.Clock), TestContext.Current.CancellationToken);
        var evidenceReader = new ChangeBeforeClaimReader(evidenceFixture.Correlation, () =>
        {
            evidenceFixture.Clock.Advance(TimeSpan.FromSeconds(1));
            evidenceFixture.Correlation.Record(UnavailableObservation(evidenceFixture.Clock), TestContext.Current.CancellationToken);
        });
        var evidenceCoordinator = CreateCoordinator(host, evidenceReader);
        var evidenceExecutionId = StartRunning(host);

        var evidenceException = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            evidenceCoordinator.AdmitAsync(evidenceExecutionId, Origin(), TestContext.Current.CancellationToken));
        Assert.Equal("Correlated incident admission denied.", evidenceException.Message);
        Assert.Null(evidenceCoordinator.FindObservation(evidenceExecutionId));
    }

    [Fact]
    public async Task RecoveredThenReopenedIncidentCanReceiveNewAdmission()
    {
        await using var host = IncidentPilotApplicationHost.Create();
        var fixture = CreateFixture(host);
        fixture.Correlation.Record(DegradedObservation(fixture.Clock), TestContext.Current.CancellationToken);

        var firstId = StartRunning(host);
        await fixture.Coordinator.AdmitAsync(firstId, Origin(), TestContext.Current.CancellationToken);
        CloseFailed(host, firstId);

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        fixture.Correlation.Record(HealthyObservation(fixture.Clock), TestContext.Current.CancellationToken);
        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        fixture.Correlation.Record(DegradedObservation(fixture.Clock), TestContext.Current.CancellationToken);

        var reopenedId = StartRunning(host);
        await fixture.Coordinator.AdmitAsync(reopenedId, Origin(), TestContext.Current.CancellationToken);
        Assert.NotNull(fixture.Coordinator.FindObservation(reopenedId));
        Assert.NotEqual(
            fixture.Coordinator.FindObservation(firstId)!.IncidentId,
            fixture.Coordinator.FindObservation(reopenedId)!.IncidentId);
    }

    [Fact]
    public async Task ExistingOperatorScopeResourceLifecycleAndOriginChecksRemainEnforced()
    {
        await using var host = IncidentPilotApplicationHost.Create();
        var fixture = CreateFixture(host);
        fixture.Correlation.Record(DegradedObservation(fixture.Clock), TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Coordinator.AdmitAsync(
            Guid.NewGuid(), Origin(), TestContext.Current.CancellationToken));

        var unauthorizedOrigin = new AdvisoryExecutionOrigin(
            "synthetic-untrusted-principal", AdvisoryExecutionPurpose.Delegation);
        var executionId = StartRunning(host);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Coordinator.AdmitAsync(
            executionId, unauthorizedOrigin, TestContext.Current.CancellationToken));

        var wrongPurpose = new AdvisoryExecutionOrigin(
            LocalOperatorAuthenticationHandler.OperatorSubject, AdvisoryExecutionPurpose.IncidentInvestigation);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Coordinator.AdmitAsync(
            executionId, wrongPurpose, TestContext.Current.CancellationToken));

        Assert.Null(fixture.Coordinator.FindObservation(executionId));
    }

    [Fact]
    public async Task UnauthorizedExecutionCannotClaimIncident()
    {
        await using var host = IncidentPilotApplicationHost.Create();
        var fixture = CreateFixture(host);
        fixture.Correlation.Record(DegradedObservation(fixture.Clock), TestContext.Current.CancellationToken);
        var evidence = await fixture.Correlation.ReadLatestAsync(
            IncidentPilotApplicationHost.Scope.OrganizationId,
            IncidentPilotApplicationHost.Scope.WebsiteId,
            TestContext.Current.CancellationToken);

        Assert.Throws<ArgumentException>(() => fixture.Correlation.TryClaimIncident(
            evidence!, Guid.Empty, TestContext.Current.CancellationToken));

        var unauthorizedId = Guid.NewGuid();
        host.Factory.Services.GetRequiredService<IExecutionLifecycleStore>().Start(
            unauthorizedId,
            AdvisoryExecutionPurpose.Delegation,
            new WorkItemSeed(IncidentPilotApplicationHost.Scope.OrganizationId, "unauthorized")
            {
                ResourceScope = IncidentPilotApplicationHost.Scope
            },
            new AdvisoryExecutionOrigin("synthetic-untrusted", AdvisoryExecutionPurpose.Delegation));

        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Coordinator.AdmitAsync(
            unauthorizedId, Origin(), TestContext.Current.CancellationToken));
        Assert.Null(fixture.Coordinator.FindObservation(unauthorizedId));
    }

    [Fact]
    public async Task LegacySyntheticReaderRemainsCompatibleAndNoProviderDispatchOccurs()
    {
        await using var host = IncidentPilotApplicationHost.Create();
        var coordinator = host.Factory.Services.GetRequiredService<IncidentPilotCoordinator>();
        var executionId = StartRunning(host);

        var triage = await coordinator.AdmitAsync(
            executionId, Origin(), TestContext.Current.CancellationToken);

        Assert.Equal(IncidentPilotApplicationHost.CreateObservation(), triage.Observation);
        Assert.Same(triage.Observation, coordinator.FindObservation(executionId));
        Assert.Equal(0, host.ModelCalls.Values.Sum());
    }

    private static CorrelatedFixture CreateFixture(IncidentPilotApplicationHost host)
    {
        var resources = host.Factory.Services.GetRequiredService<ApprovedPilotResources>();
        var approval = new ApprovedWebsiteMonitoring(
            IncidentPilotApplicationHost.Scope,
            new Uri("https://status.example.com/health"),
            TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(1));
        var correlation = new IncidentCorrelationService(resources, approval, host.Clock);
        var coordinator = CreateCoordinator(host, correlation);
        return new CorrelatedFixture(correlation, coordinator, host.Clock);
    }

    private static IncidentPilotCoordinator CreateCoordinator(
        IncidentPilotApplicationHost host,
        IWebsiteDiagnosticEvidenceReader reader)
    {
        var services = host.Factory.Services;
        return new IncidentPilotCoordinator(
            services.GetRequiredService<ApprovedPilotResources>(),
            services.GetRequiredService<IncidentTriageService>(),
            services.GetRequiredService<IExecutionLifecycleStore>(),
            services.GetRequiredService<EngineeringWorkspaceService>(),
            services.GetRequiredService<IndependentQaService>(),
            services.GetRequiredService<WorkAssessmentService>(),
            services.GetRequiredService<IToolAuditEvidenceReader>(),
            host.Clock,
            LocalOperatorAuthenticationHandler.OperatorSubject,
            reader);
    }

    private static Guid StartRunning(IncidentPilotApplicationHost host)
    {
        var id = Guid.NewGuid();
        host.Factory.Services.GetRequiredService<IExecutionLifecycleStore>().Start(
            id,
            AdvisoryExecutionPurpose.Delegation,
            new WorkItemSeed(IncidentPilotApplicationHost.Scope.OrganizationId, "Synthetic correlated incident")
            {
                ResourceScope = IncidentPilotApplicationHost.Scope
            },
            Origin());
        return id;
    }

    private static AdvisoryExecutionOrigin Origin() => new(
        LocalOperatorAuthenticationHandler.OperatorSubject,
        AdvisoryExecutionPurpose.Delegation);

    private static void CloseFailed(IncidentPilotApplicationHost host, Guid executionId) =>
        host.Factory.Services.GetRequiredService<IExecutionLifecycleStore>().Transition(
            executionId,
            ExecutionLifecycleStatus.Failed,
            ExecutionLifecycleReason.ExecutionException);

    private static WebsiteHealthObservation DegradedObservation(TimeProvider clock) => new(
        Guid.NewGuid(), IncidentPilotApplicationHost.Scope.OrganizationId,
        IncidentPilotApplicationHost.Scope.WebsiteId, clock.GetUtcNow(),
        WebsiteObservationOutcome.Degraded, WebsiteObservationReason.SlowResponse,
        200, TimeSpan.FromSeconds(2));

    private static WebsiteHealthObservation UnavailableObservation(TimeProvider clock) => new(
        Guid.NewGuid(), IncidentPilotApplicationHost.Scope.OrganizationId,
        IncidentPilotApplicationHost.Scope.WebsiteId, clock.GetUtcNow(),
        WebsiteObservationOutcome.Unavailable, WebsiteObservationReason.ServerError,
        503, TimeSpan.FromSeconds(1));

    private static WebsiteHealthObservation HealthyObservation(TimeProvider clock) => new(
        Guid.NewGuid(), IncidentPilotApplicationHost.Scope.OrganizationId,
        IncidentPilotApplicationHost.Scope.WebsiteId, clock.GetUtcNow(),
        WebsiteObservationOutcome.Healthy, WebsiteObservationReason.SuccessfulResponse,
        200, TimeSpan.FromMilliseconds(100));

    private sealed record CorrelatedFixture(
        IncidentCorrelationService Correlation,
        IncidentPilotCoordinator Coordinator,
        AdjustableTimeProvider Clock);

    private sealed class ChangeBeforeClaimReader(
        ICorrelatedIncidentEvidenceReader correlation,
        Action change)
        : ICorrelatedIncidentEvidenceReader
    {
        public async Task<IncidentObservation?> ReadLatestAsync(
            string organizationId,
            string websiteId,
            CancellationToken cancellationToken)
        {
            var evidence = await correlation.ReadLatestAsync(
                organizationId, websiteId, cancellationToken);
            change();
            return evidence;
        }

        public bool TryClaimIncident(
            IncidentObservation expectedObservation,
            Guid executionId,
            CancellationToken cancellationToken) =>
            correlation.TryClaimIncident(expectedObservation, executionId, cancellationToken);
    }
}
