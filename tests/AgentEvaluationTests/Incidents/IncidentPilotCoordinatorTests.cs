using AgentEvaluationTests.Security;
using Agents.Runtime.Context;
using Agents.WebAPI.Security;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Runtime;
using Organization.Application.Security;
using Organization.Application.Services.Incidents;
using Organization.Application.Services.Security;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.Incidents;
using Organization.Domain.Resources;
using Organization.Domain.WorkItems;
using Microsoft.Extensions.DependencyInjection;

namespace AgentEvaluationTests.Incidents;

public sealed class IncidentPilotCoordinatorTests
{
    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, true, true, false)]
    public async Task MissingOrIncompletePilotConfigurationCannotAdmitIncident(
        bool provideScope,
        bool provideReader,
        bool provideFile,
        bool provideValidationTerminal)
    {
        await using var host = IncidentPilotApplicationHost.Create(
            provideScope: provideScope,
            provideReader: provideReader,
            provideFile: provideFile,
            provideValidationTerminal: provideValidationTerminal);
        var coordinator = host.Factory.Services.GetRequiredService<IncidentPilotCoordinator>();

        Assert.False(coordinator.IsConfigured);
        if (provideReader || provideFile || provideValidationTerminal)
        {
            Assert.True(coordinator.RequiresIntegratedHandoff);
        }

        if (provideReader)
        {
            var id = StartRunning(host);
            await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.AdmitAsync(
                id,
                Origin(),
                TestContext.Current.CancellationToken));
            Assert.Equal(0, host.Reader!.Calls);
        }
    }

    [Fact]
    public async Task UntrustedInitiatingPrincipalIsDeniedBeforeMonitoringRead()
    {
        await using var host = IncidentPilotApplicationHost.Create();
        var id = StartRunning(host);
        var untrusted = new AdvisoryExecutionOrigin("synthetic-untrusted-principal",
            AdvisoryExecutionPurpose.Delegation);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            host.Factory.Services.GetRequiredService<IncidentPilotCoordinator>()
                .AdmitAsync(id, untrusted, TestContext.Current.CancellationToken));

        Assert.Equal("Integrated incident authority unavailable.", exception.Message);
        Assert.Equal(0, host.Reader!.Calls);
        Assert.Null(host.Factory.Services.GetRequiredService<IncidentPilotCoordinator>()
            .FindObservation(id));
    }

    [Fact]
    public async Task MissingAndUnauthorizedExecutionsCannotBeAdmitted()
    {
        await using var host = IncidentPilotApplicationHost.Create();
        var coordinator = host.Factory.Services.GetRequiredService<IncidentPilotCoordinator>();
        var missingId = Guid.NewGuid();
        var missing = await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.AdmitAsync(
            missingId, Origin(), TestContext.Current.CancellationToken));
        Assert.Equal("Incident execution is not authorized.", missing.Message);

        var unauthorizedId = Guid.NewGuid();
        var untrustedOrigin = new AdvisoryExecutionOrigin(
            "synthetic-untrusted-principal", AdvisoryExecutionPurpose.Delegation);
        host.Factory.Services.GetRequiredService<IExecutionLifecycleStore>().Start(
            unauthorizedId,
            AdvisoryExecutionPurpose.Delegation,
            new WorkItemSeed(IncidentPilotApplicationHost.Scope.OrganizationId,
                "Synthetic unauthorized execution")
            {
                ResourceScope = IncidentPilotApplicationHost.Scope
            },
            untrustedOrigin);
        var unauthorized = await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.AdmitAsync(
            unauthorizedId, Origin(), TestContext.Current.CancellationToken));
        Assert.Equal("Incident execution is not authorized.", unauthorized.Message);
        Assert.Equal(0, host.Reader!.Calls);
    }

    [Theory]
    [InlineData(WebsiteObservationOutcome.Healthy)]
    [InlineData(WebsiteObservationOutcome.Inconclusive)]
    public async Task HealthyAndInconclusiveObservationsCannotAuthorizeRemediation(
        WebsiteObservationOutcome outcome)
    {
        await using var host = IncidentPilotApplicationHost.Create(
            observation: IncidentPilotApplicationHost.CreateObservation(outcome: outcome));
        var id = StartRunning(host);
        var coordinator = host.Factory.Services.GetRequiredService<IncidentPilotCoordinator>();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.AdmitAsync(
            id, Origin(), TestContext.Current.CancellationToken));

        Assert.Equal("Observation does not authorize remediation.", exception.Message);
        Assert.Null(coordinator.FindObservation(id));
        Assert.Equal(1, host.Reader!.Calls);
    }

    [Theory]
    [InlineData(WebsiteObservationOutcome.Degraded)]
    [InlineData(WebsiteObservationOutcome.Unavailable)]
    public async Task ValidDegradedAndUnavailableObservationsArePinnedWithDeterministicTriage(
        WebsiteObservationOutcome outcome)
    {
        var observation = IncidentPilotApplicationHost.CreateObservation(outcome: outcome);
        await using var host = IncidentPilotApplicationHost.Create(observation: observation);
        var id = StartRunning(host);
        var coordinator = host.Factory.Services.GetRequiredService<IncidentPilotCoordinator>();

        var triage = await coordinator.AdmitAsync(
            id, Origin(), TestContext.Current.CancellationToken);

        Assert.Same(observation, triage.Observation);
        Assert.Same(observation, coordinator.FindObservation(id));
        Assert.Equal(outcome == WebsiteObservationOutcome.Degraded
                ? IncidentSeverity.Medium
                : IncidentSeverity.High,
            triage.Severity);
        Assert.Equal(new[] { EmployeeRole.SRE }, triage.RequiredRoles.ToArray());
        Assert.False(host.Factory.Services.GetRequiredService<IExecutionLifecycleStore>()
            .GetWorkItem(id)!.Work.PlanRecorded);
        Assert.All(host.ModelCalls.Values, count => Assert.Equal(0, count));
    }

    [Theory]
    [InlineData("empty-incident")]
    [InlineData("empty-observation")]
    [InlineData("default-time")]
    [InlineData("non-utc-time")]
    [InlineData("future-time")]
    [InlineData("organization-mismatch")]
    [InlineData("website-mismatch")]
    public async Task InvalidMissingFutureOrMismatchedObservationIsRejected(string variant)
    {
        var observation = IncidentPilotApplicationHost.CreateObservation() with
        {
            IncidentId = variant == "empty-incident"
                ? Guid.Empty
                : Guid.Parse("b8a4d3ed-5f3f-4f0e-a4df-f6a0ab80f2f5"),
            ObservationId = variant == "empty-observation"
                ? Guid.Empty
                : Guid.Parse("4fa5a0ec-3bb1-4e82-8f3f-8cb7f405d4d8"),
            ObservedAtUtc = variant switch
            {
                "default-time" => default,
                "non-utc-time" => new DateTimeOffset(
                    2026, 12, 27, 13, 0, 0, TimeSpan.FromHours(1)),
                "future-time" => IncidentPilotApplicationHost.Now.AddMinutes(1),
                _ => IncidentPilotApplicationHost.Now.AddMinutes(-1)
            },
            OrganizationId = variant == "organization-mismatch"
                ? "synthetic-other-organization"
                : IncidentPilotApplicationHost.Scope.OrganizationId,
            WebsiteId = variant == "website-mismatch"
                ? "synthetic-other-site"
                : IncidentPilotApplicationHost.Scope.WebsiteId
        };
        await using var host = IncidentPilotApplicationHost.Create(observation: observation);
        var id = StartRunning(host);

        var exception = await Record.ExceptionAsync(() =>
            host.Factory.Services.GetRequiredService<IncidentPilotCoordinator>()
                .AdmitAsync(id, Origin(), TestContext.Current.CancellationToken));
        Assert.NotNull(exception);
        if (variant is "empty-incident" or "empty-observation" or "default-time" or "non-utc-time")
        {
            Assert.IsAssignableFrom<ArgumentException>(exception);
        }
        else
        {
            Assert.IsType<InvalidOperationException>(exception);
        }

        Assert.Null(host.Factory.Services.GetRequiredService<IncidentPilotCoordinator>()
            .FindObservation(id));
    }

    [Fact]
    public async Task MissingObservationIsRejectedAndCancellationPreventsAdmission()
    {
        await using var missingHost = IncidentPilotApplicationHost.Create(
            returnMissingObservation: true);
        var missingId = StartRunning(missingHost);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            missingHost.Factory.Services.GetRequiredService<IncidentPilotCoordinator>()
                .AdmitAsync(missingId, Origin(), TestContext.Current.CancellationToken));
        Assert.Equal(1, missingHost.Reader!.Calls);

        await using var cancelledHost = IncidentPilotApplicationHost.Create();
        var cancelledId = StartRunning(cancelledHost);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            cancelledHost.Factory.Services.GetRequiredService<IncidentPilotCoordinator>()
                .AdmitAsync(cancelledId, Origin(), cancellation.Token));
        Assert.Equal(0, cancelledHost.Reader!.Calls);
    }

    [Fact]
    public async Task RepeatedObservationAndRepeatedExecutionAdmissionAreDenied()
    {
        await using var host = IncidentPilotApplicationHost.Create();
        var coordinator = host.Factory.Services.GetRequiredService<IncidentPilotCoordinator>();
        var firstId = StartRunning(host);
        await coordinator.AdmitAsync(firstId, Origin(), TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.AdmitAsync(
            firstId, Origin(), TestContext.Current.CancellationToken));
        Assert.Equal(1, host.Reader!.Calls);
        CloseFailed(host, firstId);

        var secondId = StartRunning(host);
        await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.AdmitAsync(
            secondId, Origin(), TestContext.Current.CancellationToken));
        Assert.Equal(2, host.Reader.Calls);
        Assert.Null(coordinator.FindObservation(secondId));
    }

    [Fact]
    public async Task IncidentRetentionIsBoundedToThirtyTwoAdmissions()
    {
        await using var host = IncidentPilotApplicationHost.Create();
        var coordinator = host.Factory.Services.GetRequiredService<IncidentPilotCoordinator>();
        for (var index = 1; index <= 32; index++)
        {
            var observationId = Guid.Parse($"00000000-0000-0000-0000-{index:D12}");
            host.Reader!.Observation = IncidentPilotApplicationHost.CreateObservation(
                observationId: observationId);
            var id = StartRunning(host);
            await coordinator.AdmitAsync(id, Origin(), TestContext.Current.CancellationToken);
            CloseFailed(host, id);
        }

        host.Reader!.Observation = IncidentPilotApplicationHost.CreateObservation(
            observationId: Guid.Parse("00000000-0000-0000-0000-000000000033"));
        var overflowId = StartRunning(host);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            coordinator.AdmitAsync(overflowId, Origin(), TestContext.Current.CancellationToken));

        Assert.Equal("Incident admission capacity unavailable.", exception.Message);
        Assert.Equal(32, host.Reader.Calls);
        Assert.Null(coordinator.FindObservation(overflowId));
    }

    [Fact]
    public async Task SreStageRequiresAnIntegrityValidCorrelatedDiagnosticAudit()
    {
        await using var host = IncidentPilotApplicationHost.Create();
        var id = StartRunning(host);
        var coordinator = host.Factory.Services.GetRequiredService<IncidentPilotCoordinator>();
        await coordinator.AdmitAsync(id, Origin(), TestContext.Current.CancellationToken);
        var assignment = CreateSreAssignment(host, id);
        var store = host.Factory.Services.GetRequiredService<IExecutionLifecycleStore>();
        store.RecordPlan(id, [assignment]);
        store.StartAssignment(id, assignment.AssignmentId);
        Assert.False(coordinator.HasStageEvidence(id, assignment));

        var journal = host.Factory.Services.GetRequiredService<IToolAuditJournal>();
        AppendDiagnosticPair(journal, id, assignment,
            IncidentPilotApplicationHost.Scope.WebsiteId);
        Assert.True(coordinator.HasStageEvidence(id, assignment));

        var mismatched = assignment with { EmployeeId = "synthetic-other-employee" };
        Assert.False(coordinator.HasStageEvidence(id, mismatched));
    }

    [Fact]
    public async Task SreDiagnosticAuditWithMismatchedWebsiteOrAssignmentIsRejected()
    {
        await using var host = IncidentPilotApplicationHost.Create();
        var id = StartRunning(host);
        var coordinator = host.Factory.Services.GetRequiredService<IncidentPilotCoordinator>();
        await coordinator.AdmitAsync(id, Origin(), TestContext.Current.CancellationToken);
        var assignment = CreateSreAssignment(host, id);
        var store = host.Factory.Services.GetRequiredService<IExecutionLifecycleStore>();
        store.RecordPlan(id, [assignment]);
        store.StartAssignment(id, assignment.AssignmentId);
        AppendDiagnosticPair(
            host.Factory.Services.GetRequiredService<IToolAuditJournal>(),
            id,
            assignment,
            "synthetic-substituted-website");

        Assert.False(coordinator.HasStageEvidence(id, assignment));
    }

    [Fact]
    public async Task EngineeringCandidateAndIndependentQaReceiptAreRequiredAndAssignmentBound()
    {
        await using var host = IncidentPilotApplicationHost.Create();
        var id = StartRunning(host);
        var coordinator = host.Factory.Services.GetRequiredService<IncidentPilotCoordinator>();
        await coordinator.AdmitAsync(id, Origin(), TestContext.Current.CancellationToken);
        var directory = host.Factory.Services.GetRequiredService<EmployeeDirectory>();
        var cto = directory.RequireActive("CTO");
        var engineer = directory.RequireActive("SoftwareEngineer");
        var qa = directory.RequireActive("QAEngineer");
        var engineerAssignment = new WorkAssignment(
            Guid.NewGuid(), 2, cto.Id, engineer.Id, "SoftwareEngineer",
            "Synthetic engineer", "Create a synthetic candidate", ["criterion"], [],
            WorkAssignmentStatus.Planned);
        var qaAssignment = new WorkAssignment(
            Guid.NewGuid(), 3, cto.Id, qa.Id, "QAEngineer",
            "Synthetic QA", "Validate the synthetic candidate", ["criterion"], [],
            WorkAssignmentStatus.Planned);
        var store = host.Factory.Services.GetRequiredService<IExecutionLifecycleStore>();
        var sreAssignment = CreateSreAssignment(host, id);
        store.RecordPlan(id, [sreAssignment, engineerAssignment, qaAssignment]);
        store.StartAssignment(id, sreAssignment.AssignmentId);
        store.FinishAssignment(id, sreAssignment.AssignmentId, WorkAssignmentStatus.Completed);
        store.StartAssignment(id, engineerAssignment.AssignmentId);

        var engineerTools = EngineeringApplicationTestHost.Functions(
            host.Factory.Services.GetRequiredKeyedService<AIAgent>("SoftwareEngineer"));
        var read = Assert.Single(engineerTools,
            function => function.Name == "ReadApprovedEngineeringFile");
        var apply = Assert.Single(engineerTools,
            function => function.Name == "ApplyIsolatedRemediation");
        var usage = host.Factory.Services.GetRequiredService<UsageExecutionContext>();
        using (usage.BeginAdvisoryScope(id, Origin()))
        using (usage.BeginScope(id, engineerAssignment.AssignmentId))
        {
            var approvedFile = Assert.IsType<EngineeringFileView>(await read.InvokeAsync(
                new AIFunctionArguments(), TestContext.Current.CancellationToken));
            var candidate = Assert.IsType<EngineeringCandidate>(await apply.InvokeAsync(
                new AIFunctionArguments(new Dictionary<string, object?>
                {
                    ["expectedBaseSha256"] = approvedFile.ContentSha256,
                    ["oldText"] = "old",
                    ["newText"] = "new"
                }), TestContext.Current.CancellationToken));
            Assert.Equal(engineerAssignment.AssignmentId, candidate.Data.AssignmentId);
        }

        Assert.True(coordinator.HasStageEvidence(id, engineerAssignment with
        {
            Status = WorkAssignmentStatus.Running
        }));
        Assert.Equal(IncidentPilotApplicationHost.Scope.RepositoryRevision,
            host.Factory.Services.GetRequiredService<EngineeringWorkspaceService>()
                .FindCandidate(id)!.Data.BaseRevision);
        store.FinishAssignment(id, engineerAssignment.AssignmentId,
            WorkAssignmentStatus.Completed);
        store.StartAssignment(id, qaAssignment.AssignmentId);
        Assert.False(coordinator.HasStageEvidence(id, qaAssignment with
        {
            Status = WorkAssignmentStatus.Running
        }));
        Assert.False(coordinator.HasStageEvidence(id, qaAssignment with
        {
            AssignmentId = Guid.NewGuid(),
            Status = WorkAssignmentStatus.Running
        }));
    }

    [Fact]
    public async Task AuthorityLossDuringMonitoringReadPreventsIncidentBinding()
    {
        await using var host = IncidentPilotApplicationHost.Create();
        var id = StartRunning(host);
        var store = host.Factory.Services.GetRequiredService<IExecutionLifecycleStore>();
        host.Reader!.BeforeReturn = () => store.Transition(
            id,
            ExecutionLifecycleStatus.Failed,
            ExecutionLifecycleReason.ExecutionException);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            host.Factory.Services.GetRequiredService<IncidentPilotCoordinator>()
                .AdmitAsync(id, Origin(), TestContext.Current.CancellationToken));

        Assert.Equal("Incident authority changed.", exception.Message);
        Assert.Null(host.Factory.Services.GetRequiredService<IncidentPilotCoordinator>()
            .FindObservation(id));
    }

    private static Guid StartRunning(IncidentPilotApplicationHost host)
    {
        var id = Guid.NewGuid();
        host.Factory.Services.GetRequiredService<IExecutionLifecycleStore>().Start(
            id,
            AdvisoryExecutionPurpose.Delegation,
            new WorkItemSeed(IncidentPilotApplicationHost.Scope.OrganizationId,
                "Synthetic incident coordinator test")
            {
                ResourceScope = IncidentPilotApplicationHost.Scope
            },
            Origin());
        return id;
    }

    private static AdvisoryExecutionOrigin Origin() => new(
        LocalOperatorAuthenticationHandler.OperatorSubject,
        AdvisoryExecutionPurpose.Delegation);

    private static void CloseFailed(IncidentPilotApplicationHost host, Guid id) =>
        host.Factory.Services.GetRequiredService<IExecutionLifecycleStore>().Transition(
            id,
            ExecutionLifecycleStatus.Failed,
            ExecutionLifecycleReason.ExecutionException);

    private static WorkAssignment CreateSreAssignment(
        IncidentPilotApplicationHost host,
        Guid executionId)
    {
        var directory = host.Factory.Services.GetRequiredService<EmployeeDirectory>();
        return new WorkAssignment(
            Guid.NewGuid(),
            1,
            directory.RequireActive("CTO").Id,
            directory.RequireActive("SRE").Id,
            "SRE",
            "Synthetic diagnostics",
            "Read synthetic approved diagnostics",
            ["Preserve observation identity"],
            [],
            WorkAssignmentStatus.Planned);
    }

    private static void AppendDiagnosticPair(
        IToolAuditJournal journal,
        Guid executionId,
        WorkAssignment assignment,
        string resourceId)
    {
        var invocationId = Guid.NewGuid();
        var first = new ToolAuditEntry(
            invocationId,
            IncidentPilotApplicationHost.Now,
            IncidentPilotApplicationHost.Scope.OrganizationId,
            assignment.EmployeeId,
            "SRE",
            executionId,
            assignment.AssignmentId,
            ResourceReadOperation.ReadWebsiteDiagnostics.ToString(),
            resourceId,
            ToolAuditOutcome.Authorized,
            "PolicyAllowed",
            ResourceAuthorization.PolicyVersion);
        journal.Append(first);
        journal.Append(first with
        {
            OccurredAtUtc = IncidentPilotApplicationHost.Now.AddSeconds(1),
            Outcome = ToolAuditOutcome.Completed,
            Reason = "ReadCompleted"
        });
    }
}
