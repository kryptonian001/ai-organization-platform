using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AgentEvaluationTests.Infrastructure;
using AgentEvaluationTests.Security;
using Agents.WebAPI.Extensions;
using Agents.WebAPI.Monitoring;
using Agents.WebAPI.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Organization.Application.Interfaces.Monitoring;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Application.Services.Incidents;
using Organization.Application.Services.Monitoring;
using Organization.Application.Services.Security;
using Organization.Contracts.Models.Delegation;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;
using Organization.Domain.Incidents;
using Organization.Domain.Resources;
using Organization.Domain.Security;
using Organization.Domain.WorkItems;

namespace AgentEvaluationTests.Monitoring;

public sealed class EndToEndMonitoringEvaluationTests
{
    public static TheoryData<string> Providers => new() { "OpenAI", "Ollama" };

    [Fact]
    public async Task HealthyObservationHasNoIncidentAdmissionOrModelDispatch()
    {
        await using var host = IncidentPilotApplicationHost.Create(
            "Ollama",
            IncidentPilotApplicationHost.PositiveReplies(),
            provideReader: false);
        await using var derived = CreateDerivedFactory(host);
        var probe = derived.Probe;

        var correlation = derived.Services.GetRequiredService<IncidentCorrelationService>();
        var monitoring = derived.Services.GetRequiredService<WebsiteMonitoringService>();
        probe.Status = 200;

        var observation = await monitoring.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(WebsiteObservationOutcome.Healthy, observation.Outcome);
        Assert.Contains(correlation.GetRecentObservations(), item => ReferenceEquals(item, observation));
        Assert.Null(correlation.ActiveIncident);

        Assert.Same(host.Clock,
            derived.Services.GetRequiredService<TimeProvider>());

        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(derived.Factory);
        using var response = await client.PostAsJsonAsync(
            "/test/cto/delegate",
            new DelegationRequest("Investigate a healthy synthetic website result."),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.All(host.ModelCalls.Values, count => Assert.Equal(0, count));
        Assert.Equal(1, probe.CallCount);
        Assert.IsType<SyntheticProbe>(
            derived.Services.GetRequiredService<IWebsiteHealthProbe>());
        Assert.DoesNotContain(derived.Services.GetServices<IHostedService>(),
            hosted => hosted is WebsiteMonitoringWorker);
        AssertNoProviderDispatch(host);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task CompleteGovernedWorkflowUsesActualMonitoringObservation(string provider)
    {
        await using var host = IncidentPilotApplicationHost.Create(
            provider,
            IncidentPilotApplicationHost.PositiveReplies(),
            provideReader: false);
        await using var derived = CreateDerivedFactory(host);
        var probe = derived.Probe;

        var correlation = derived.Services.GetRequiredService<IncidentCorrelationService>();
        var monitoring = derived.Services.GetRequiredService<WebsiteMonitoringService>();
        AssertSameCorrelationInstances(derived.Services, correlation);

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        probe.Status = 503;
        var observation = await monitoring.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(WebsiteObservationOutcome.Unavailable, observation.Outcome);
        Assert.Contains(correlation.GetRecentObservations(), item => ReferenceEquals(item, observation));
        Assert.Same(observation, correlation.ActiveIncident!.LatestObservation);
        Assert.NotEqual(Guid.Empty, correlation.ActiveIncident.IncidentId);

        var latest = await correlation.ReadLatestAsync(
            IncidentPilotApplicationHost.Scope.OrganizationId,
            IncidentPilotApplicationHost.Scope.WebsiteId,
            TestContext.Current.CancellationToken);
        Assert.NotNull(latest);
        Assert.Equal(observation.ObservationId, latest!.ObservationId);
        Assert.Equal(correlation.ActiveIncident.IncidentId, latest.IncidentId);
        Assert.All(host.ModelCalls.Values, count => Assert.Equal(0, count));

        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(derived.Factory);
        using var delegation = await client.PostAsJsonAsync(
            "/test/cto/delegate",
            new DelegationRequest("Investigate the synthetic website incident."),
            TestContext.Current.CancellationToken);
        var delegationBody = await delegation.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, delegation.StatusCode);
        using var delegationJson = JsonDocument.Parse(delegationBody);
        var executionId = delegationJson.RootElement.GetProperty("executionId").GetGuid();
        Assert.Equal("Completed", delegationJson.RootElement.GetProperty("status").GetString());

        Assert.Equal(executionId, correlation.ActiveIncident!.AdmittedExecutionId);
        Assert.Contains(observation.ObservationId.ToString(),
            host.ModelInputs["CTO"].First(), StringComparison.Ordinal);

        var services = derived.Services;
        var store = services.GetRequiredService<IExecutionLifecycleStore>();
        var work = store.GetWorkItem(executionId);
        Assert.NotNull(work);
        Assert.Equal(LocalOperatorAuthenticationHandler.OperatorSubject,
            work!.Execution.InitiatingPrincipal);
        Assert.Equal(IncidentPilotApplicationHost.Scope, work.Work.ResourceScope);

        var assignments = work.Work.Assignments.OrderBy(item => item.Sequence).ToArray();
        Assert.Equal(new[] { "SRE", "SoftwareEngineer", "QAEngineer" },
            assignments.Select(item => item.AgentKey));
        Assert.All(assignments, item =>
        {
            Assert.Equal(WorkAssignmentStatus.Completed, item.Status);
            Assert.Equal(services.GetRequiredService<EmployeeDirectory>()
                .RequireActive(item.AgentKey).Id, item.EmployeeId);
            Assert.Equal(services.GetRequiredService<EmployeeDirectory>()
                .RequireActive("CTO").Id, item.AssignedByEmployeeId);
        });

        var sreAssignment = Assert.Single(assignments, item => item.AgentKey == "SRE");
        var engineerAssignment = Assert.Single(assignments, item => item.AgentKey == "SoftwareEngineer");
        var qaAssignment = Assert.Single(assignments, item => item.AgentKey == "QAEngineer");

        var coordinator = services.GetRequiredService<IncidentPilotCoordinator>();
        Assert.Equal(correlation.ActiveIncident.IncidentId,
            coordinator.FindObservation(executionId)!.IncidentId);
        Assert.Equal(observation.ObservationId,
            coordinator.FindObservation(executionId)!.ObservationId);

        var candidate = services.GetRequiredService<EngineeringWorkspaceService>()
            .FindCandidate(executionId);
        Assert.NotNull(candidate);
        Assert.Equal(engineerAssignment.AssignmentId, candidate!.Data.AssignmentId);
        Assert.Equal(engineerAssignment.EmployeeId, candidate.Data.EmployeeId);
        Assert.Equal(IncidentPilotApplicationHost.Scope.EngineerWorkspaceId,
            candidate.Data.WorkspaceId);

        var qaService = services.GetRequiredService<IndependentQaService>();
        var qaEvidence = qaService.GetVerifiedEvidence(executionId, qaAssignment.AssignmentId);
        Assert.NotNull(qaEvidence);
        Assert.Equal(IncidentPilotApplicationHost.Scope.QaWorkspaceId,
            qaEvidence!.QaWorkspaceId);
        var qaRecord = qaService.FindRecord(executionId, qaAssignment.AssignmentId);
        Assert.NotNull(qaRecord);
        Assert.Equal(qaEvidence, qaRecord.Evidence);
        Assert.Equal(candidate.EvidenceSha256, qaRecord.Report.CandidateEvidenceSha256);
        Assert.Equal(candidate.Data.AfterSha256, qaRecord.Report.MaterializedContentSha256);
        Assert.Equal(qaRecord.Report.MaterializedRevision, qaEvidence.Target.CandidateRevision);

        using var assessmentResponse = await client.GetAsync(
            $"/test/incidents/{executionId}/assessment",
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, assessmentResponse.StatusCode);
        var assessment = await assessmentResponse.Content
            .ReadFromJsonAsync<IncidentPilotAssessment>(
                TestContext.Current.CancellationToken);
        Assert.NotNull(assessment);
        Assert.Equal(observation.ObservationId,
            assessment!.Triage.Observation.ObservationId);
        Assert.Equal(WorkAssessmentDisposition.CriteriaSatisfied,
            assessment.Assessment!.Disposition);
        Assert.Equal(qaEvidence.Target, assessment.ApprovalTarget);

        var audit = services.GetRequiredService<IToolAuditJournal>().GetEntries();
        var sreEntries = audit.Where(entry =>
            entry.ExecutionId == executionId &&
            entry.AssignmentId == sreAssignment.AssignmentId &&
            entry.ToolName == "ReadWebsiteDiagnostics").ToArray();
        Assert.Equal(2, sreEntries.Length);
        Assert.All(sreEntries, entry =>
        {
            Assert.Equal("SRE", entry.AgentKey);
            Assert.Equal(sreAssignment.EmployeeId, entry.EmployeeId);
            Assert.Equal(IncidentPilotApplicationHost.Scope.OrganizationId,
                entry.OrganizationId);
            Assert.Equal(IncidentPilotApplicationHost.Scope.WebsiteId,
                entry.ResourceId);
        });

        using var create = await client.PostAsJsonAsync(
            "/test/approvals", assessment.ApprovalTarget,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var pending = await create.Content.ReadFromJsonAsync<HumanApproval>(
            TestContext.Current.CancellationToken);
        Assert.NotNull(pending);
        Assert.Equal(HumanApprovalStatus.Pending, pending!.Status);
        Assert.Equal(qaEvidence.Target, pending.Target);
        Assert.Equal(LocalOperatorAuthenticationHandler.OperatorSubject,
            pending.RequestedBy);

        var approvalPath = $"/test/approvals/{pending.ApprovalId}";
        using var approve = await client.PostAsJsonAsync(
            approvalPath + "/approve", qaEvidence.Target,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        var approved = await approve.Content.ReadFromJsonAsync<HumanApproval>(
            TestContext.Current.CancellationToken);
        Assert.NotNull(approved);
        Assert.Equal(HumanApprovalStatus.Approved, approved!.Status);
        Assert.Equal(LocalOperatorAuthenticationHandler.OperatorSubject,
            approved.ApprovedBy);

        using var handoff = await client.PostAsJsonAsync(
            approvalPath + "/handoff", qaEvidence.Target,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, handoff.StatusCode);
        var consumed = await handoff.Content.ReadFromJsonAsync<HumanApproval>(
            TestContext.Current.CancellationToken);
        Assert.NotNull(consumed);
        Assert.Equal(HumanApprovalStatus.Consumed, consumed!.Status);

        using var replay = await client.PostAsJsonAsync(
            approvalPath + "/handoff", qaEvidence.Target,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, replay.StatusCode);

        Assert.Equal(1, probe.CallCount);
        Assert.IsType<SyntheticProbe>(
            derived.Services.GetRequiredService<IWebsiteHealthProbe>());
        Assert.DoesNotContain(derived.Services.GetServices<IHostedService>(),
            hosted => hosted is WebsiteMonitoringWorker);
        AssertNoProviderDispatch(host);
        Assert.DoesNotContain(services.GetRequiredService<IToolAuditJournal>().GetEntries(),
            entry => entry.ToolName.Contains("Deploy", StringComparison.OrdinalIgnoreCase) ||
                     entry.ToolName.Contains("Release", StringComparison.OrdinalIgnoreCase));
        Assert.False(store.GetWorkItem(executionId)!.Work.IsAccepted);
    }

    [Fact]
    public async Task DuplicateAdmissionPreservesEpisodeAndClaim()
    {
        await using var host = IncidentPilotApplicationHost.Create(
            "Ollama", IncidentPilotApplicationHost.PositiveReplies(), provideReader: false);
        await using var derived = CreateDerivedFactory(host);
        var probe = derived.Probe;
        var correlation = derived.Services.GetRequiredService<IncidentCorrelationService>();
        var monitoring = derived.Services.GetRequiredService<WebsiteMonitoringService>();

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        probe.Status = 503;
        await monitoring.CheckOnceAsync(TestContext.Current.CancellationToken);

        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(derived.Factory);
        using var first = await client.PostAsJsonAsync(
            "/test/cto/delegate", new DelegationRequest("First synthetic incident."),
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var firstJson = JsonDocument.Parse(await first.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken));
        var firstExecutionId = firstJson.RootElement.GetProperty("executionId").GetGuid();
        var incidentId = correlation.ActiveIncident!.IncidentId;
        var modelCountsBeforeDuplicate = host.ModelCalls
            .ToDictionary(item => item.Key, item => item.Value);

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await monitoring.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(incidentId, correlation.ActiveIncident!.IncidentId);
        Assert.Equal(firstExecutionId, correlation.ActiveIncident.AdmittedExecutionId);

        using var second = await client.PostAsJsonAsync(
            "/test/cto/delegate", new DelegationRequest("Duplicate synthetic incident."),
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, second.StatusCode);
        Assert.All(modelCountsBeforeDuplicate,
            item => Assert.Equal(item.Value, host.ModelCalls[item.Key]));
        AssertNoProviderDispatch(host);
    }

    [Fact]
    public async Task RecoveryClearsIncidentAndNextAdverseObservationStartsNewEpisode()
    {
        await using var host = IncidentPilotApplicationHost.Create(
            "Ollama", IncidentPilotApplicationHost.PositiveReplies(), provideReader: false);
        await using var derived = CreateDerivedFactory(host);
        var probe = derived.Probe;
        var correlation = derived.Services.GetRequiredService<IncidentCorrelationService>();
        var monitoring = derived.Services.GetRequiredService<WebsiteMonitoringService>();

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        probe.Status = 503;
        await monitoring.CheckOnceAsync(TestContext.Current.CancellationToken);
        var originalIncidentId = correlation.ActiveIncident!.IncidentId;

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        probe.Status = 200;
        var healthy = await monitoring.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.Null(correlation.ActiveIncident);
        var recovered = Assert.Single(correlation.GetRecoveredIncidents());
        Assert.Equal(originalIncidentId, recovered.IncidentId);
        Assert.Equal(WebsiteObservationOutcome.Healthy,
            recovered.LatestObservation.Outcome);

        var reader = derived.Services.GetRequiredService<ICorrelatedIncidentEvidenceReader>();
        Assert.Null(await reader.ReadLatestAsync(
            IncidentPilotApplicationHost.Scope.OrganizationId,
            IncidentPilotApplicationHost.Scope.WebsiteId,
            TestContext.Current.CancellationToken));

        using var recoveredClient = SyntheticIntegrationTestHost.CreateOperatorClient(derived.Factory);
        using var recoveredAdmission = await recoveredClient.PostAsJsonAsync(
            "/test/cto/delegate", new DelegationRequest("Recovered evidence cannot authorize work."),
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, recoveredAdmission.StatusCode);
        Assert.All(host.ModelCalls.Values, count => Assert.Equal(0, count));

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        probe.Status = 503;
        var reopened = await monitoring.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.NotEqual(originalIncidentId, correlation.ActiveIncident!.IncidentId);
        Assert.Equal(reopened.ObservationId,
            correlation.ActiveIncident.LatestObservation.ObservationId);
        AssertNoProviderDispatch(host);
    }

    [Fact]
    public async Task InconclusiveAndStaleEvidenceAreDeniedBeforeDispatch()
    {
        await using var host = IncidentPilotApplicationHost.Create(
            "Ollama", IncidentPilotApplicationHost.PositiveReplies(), provideReader: false);
        await using var derived = CreateDerivedFactory(host);
        var probe = derived.Probe;
        var monitoring = derived.Services.GetRequiredService<WebsiteMonitoringService>();
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(derived.Factory);

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        probe.Exception = new HttpRequestException("synthetic transport failure");
        var inconclusive = await monitoring.CheckOnceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(WebsiteObservationOutcome.Inconclusive, inconclusive.Outcome);
        using var inconclusiveResponse = await client.PostAsJsonAsync(
            "/test/cto/delegate", new DelegationRequest("Inconclusive evidence."),
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, inconclusiveResponse.StatusCode);
        Assert.All(host.ModelCalls.Values, count => Assert.Equal(0, count));

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        probe.Exception = null;
        probe.Status = 503;
        await monitoring.CheckOnceAsync(TestContext.Current.CancellationToken);

        var staleClock = derived.Services.GetRequiredService<ApprovedWebsiteMonitoring>();
        host.Clock.Advance(staleClock.Interval + staleClock.Timeout + TimeSpan.FromTicks(1));

        using var staleResponse = await client.PostAsJsonAsync(
            "/test/cto/delegate", new DelegationRequest("Stale evidence."),
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, staleResponse.StatusCode);
        Assert.All(host.ModelCalls.Values, count => Assert.Equal(0, count));
        AssertNoProviderDispatch(host);
    }

    [Theory]
    [InlineData(1, CriterionVerificationOutcome.Passed)]
    [InlineData(0, CriterionVerificationOutcome.Unverified)]
    public async Task FailedIndependentQaCannotProduceApproval(
        int exitCode,
        CriterionVerificationOutcome qaOutcome)
    {
        await using var host = IncidentPilotApplicationHost.Create(
            "Ollama",
            IncidentPilotApplicationHost.PositiveReplies(),
            provideReader: false,
            validationExitCode: exitCode,
            validationOutcome: qaOutcome);
        await using var derived = CreateDerivedFactory(host);
        var probe = derived.Probe;
        var monitoring = derived.Services.GetRequiredService<WebsiteMonitoringService>();

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        probe.Status = 503;
        await monitoring.CheckOnceAsync(TestContext.Current.CancellationToken);

        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(derived.Factory);
        using var delegation = await client.PostAsJsonAsync(
            "/test/cto/delegate", new DelegationRequest("Synthetic failed QA incident."),
            TestContext.Current.CancellationToken);
        using var delegationJson = JsonDocument.Parse(await delegation.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken));
        var executionId = delegationJson.RootElement.GetProperty("executionId").GetGuid();

        using var assessmentResponse = await client.GetAsync(
            $"/test/incidents/{executionId}/assessment",
            TestContext.Current.CancellationToken);
        var assessment = await assessmentResponse.Content
            .ReadFromJsonAsync<IncidentPilotAssessment>(
                TestContext.Current.CancellationToken);

        Assert.NotNull(assessment);
        Assert.NotEqual(WorkAssessmentDisposition.CriteriaSatisfied,
            assessment!.Assessment!.Disposition);
        Assert.Null(assessment.ApprovalTarget);

        using var denied = await client.PostAsJsonAsync(
            "/test/approvals", assessment.Assessment.Target,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, denied.StatusCode);
        Assert.DoesNotContain(derived.Services.GetRequiredService<IToolAuditJournal>().GetEntries(),
            entry => entry.ToolName.Contains("Deploy", StringComparison.OrdinalIgnoreCase) ||
                     entry.ToolName.Contains("Release", StringComparison.OrdinalIgnoreCase));
        AssertNoProviderDispatch(host);
    }

    [Fact]
    public async Task UnauthorizedOperatorCannotClaimIncidentOrDispatch()
    {
        await using var host = IncidentPilotApplicationHost.Create(
            "Ollama", IncidentPilotApplicationHost.PositiveReplies(), provideReader: false);
        await using var derived = CreateDerivedFactory(host);
        var probe = derived.Probe;
        var correlation = derived.Services.GetRequiredService<IncidentCorrelationService>();
        var monitoring = derived.Services.GetRequiredService<WebsiteMonitoringService>();

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        probe.Status = 503;
        await monitoring.CheckOnceAsync(TestContext.Current.CancellationToken);

        using var client = derived.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        using var response = await client.PostAsJsonAsync(
            "/test/cto/delegate", new DelegationRequest("Unauthorized synthetic incident."),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(correlation.ActiveIncident!.AdmittedExecutionId);
        Assert.Empty(derived.Services.GetRequiredService<IExecutionLifecycleStore>().GetAll());
        Assert.All(host.ModelCalls.Values, count => Assert.Equal(0, count));
        AssertNoProviderDispatch(host);
    }

    private static DerivedMonitoringHost CreateDerivedFactory(
        IncidentPilotApplicationHost host)
    {
        var probe = new SyntheticProbe();
        var approval = new ApprovedWebsiteMonitoring(
            IncidentPilotApplicationHost.Scope,
            new Uri("https://status.example.com/health"),
            TimeSpan.FromMinutes(1),
            TimeSpan.FromSeconds(5),
            TimeSpan.FromSeconds(1));

        var factory = host.Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddWebsiteMonitoring(approval);

            services.RemoveAll<IWebsiteHealthProbe>();
            services.AddSingleton<IWebsiteHealthProbe>(probe);

            foreach (var descriptor in services
                         .Where(item => item.ServiceType == typeof(IHostedService) &&
                                        item.ImplementationType == typeof(WebsiteMonitoringWorker))
                         .ToArray())
            {
                services.Remove(descriptor);
            }
        }));

        return new DerivedMonitoringHost(factory, probe);
    }

    private sealed class DerivedMonitoringHost(
        WebApplicationFactory<Program> factory,
        SyntheticProbe probe) : IAsyncDisposable
    {
        internal SyntheticProbe Probe { get; } = probe;
        internal WebApplicationFactory<Program> Factory { get; } = factory;
        internal IServiceProvider Services => factory.Services;

        internal HttpClient CreateClient(WebApplicationFactoryClientOptions options) =>
            factory.CreateClient(options);

        public ValueTask DisposeAsync() => factory.DisposeAsync();
    }

    private static void AssertSameCorrelationInstances(
        IServiceProvider services,
        IncidentCorrelationService correlation)
    {
        Assert.Same(correlation,
            services.GetRequiredService<IncidentCorrelationService>());
        Assert.Same(correlation,
            services.GetRequiredService<ICorrelatedIncidentEvidenceReader>());
        Assert.Same(correlation,
            services.GetRequiredService<IWebsiteDiagnosticEvidenceReader>());
    }

    private static void AssertNoProviderDispatch(IncidentPilotApplicationHost host)
    {
        Assert.Equal(0, host.ProviderGuard.RequestCount);
        Assert.Equal(0, host.OllamaTerminal.SendCount);
    }

    private sealed class SyntheticProbe : IWebsiteHealthProbe
    {
        internal int Status { get; set; } = 200;
        internal Exception? Exception { get; set; }
        internal int CallCount { get; private set; }

        public Task<int> ReadStatusAsync(
            ApprovedWebsiteMonitoring approval,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CallCount++;

            if (Exception is not null)
            {
                throw Exception;
            }

            return Task.FromResult(Status);
        }
    }
}
