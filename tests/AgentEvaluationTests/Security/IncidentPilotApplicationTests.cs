using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Agents.WebAPI.Security;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Application.Services.Incidents;
using Organization.Application.Services.Security;
using Organization.Contracts.Financial;
using Organization.Contracts.Models.Delegation;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.Incidents;
using Organization.Domain.Resources;
using Organization.Domain.Security;
using Organization.Domain.WorkItems;

namespace AgentEvaluationTests.Security;

public sealed class IncidentPilotApplicationTests
{
    public static TheoryData<string> Providers => new() { "OpenAI", "Ollama" };

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ActualCompositionRunsGovernedIncidentWorkflowAndHumanHandoff(string provider)
    {
        await using var host = IncidentPilotApplicationHost.Create(
            provider,
            IncidentPilotApplicationHost.PositiveReplies(),
            validationOutcome: CriterionVerificationOutcome.Passed);
        using var client = host.CreateOperatorClient();
        var services = host.Factory.Services;

        foreach (var role in new[] { "CTO", "SRE", "SoftwareEngineer", "QAEngineer" })
        {
            Assert.IsType<ChatClientAgent>(services.GetRequiredKeyedService<AIAgent>(role));
        }

        using var delegationResponse = await client.PostAsJsonAsync(
            "/test/cto/delegate",
            new DelegationRequest("Investigate the synthetic website incident."),
            TestContext.Current.CancellationToken);
        var delegationBody = await delegationResponse.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, delegationResponse.StatusCode);

        using var delegationJson = JsonDocument.Parse(delegationBody);
        var executionId = delegationJson.RootElement.GetProperty("executionId").GetGuid();
        Assert.Equal("Completed", delegationJson.RootElement.GetProperty("status").GetString());

        var store = services.GetRequiredService<IExecutionLifecycleStore>();
        var work = store.GetWorkItem(executionId);
        Assert.NotNull(work);
        Assert.Equal(AdvisoryExecutionPurpose.Delegation, work.Execution.Purpose);
        Assert.Equal(LocalOperatorAuthenticationHandler.OperatorSubject, work.Execution.InitiatingPrincipal);
        Assert.Equal(ExecutionLifecycleStatus.Completed, work.Execution.State.Status);
        Assert.Equal(IncidentPilotApplicationHost.Scope, work.Work.ResourceScope);
        Assert.False(work.Work.IsAccepted);

        var assignments = work.Work.Assignments.OrderBy(item => item.Sequence).ToArray();
        Assert.Equal(new[] { "SRE", "SoftwareEngineer", "QAEngineer" },
            assignments.Select(item => item.AgentKey));
        Assert.Equal(3, assignments.Select(item => item.AssignmentId).Distinct().Count());
        Assert.All(assignments, item =>
        {
            Assert.Equal(WorkAssignmentStatus.Completed, item.Status);
            Assert.Equal(services.GetRequiredService<EmployeeDirectory>()
                .RequireActive(item.AgentKey).Id, item.EmployeeId);
            Assert.Equal(services.GetRequiredService<EmployeeDirectory>()
                .RequireActive("CTO").Id, item.AssignedByEmployeeId);
        });

        var coordinator = services.GetRequiredService<IncidentPilotCoordinator>();
        var observation = host.Reader!.Observation!;
        Assert.Equal(1, host.Reader.Calls);
        Assert.Equal(observation, coordinator.FindObservation(executionId));
        Assert.Equal(new[] { EmployeeRole.SRE },
            coordinator.Assess(executionId)!.Triage.RequiredRoles.ToArray());
        Assert.Contains(observation.ObservationId.ToString(),
            host.ModelInputs["CTO"].First(), StringComparison.Ordinal);
        Assert.Contains("required assignment sequence is SRE, SoftwareEngineer, QAEngineer",
            host.ModelInputs["CTO"].First(), StringComparison.Ordinal);
        Assert.Equal(IncidentPilotApplicationHost.Scope.OrganizationId,
            host.Reader.LastOrganizationId);
        Assert.Equal(IncidentPilotApplicationHost.Scope.WebsiteId,
            host.Reader.LastWebsiteId);

        var candidate = services.GetRequiredService<EngineeringWorkspaceService>()
            .FindCandidate(executionId);
        Assert.NotNull(candidate);
        var engineerAssignment = Assert.Single(assignments, item => item.AgentKey == "SoftwareEngineer");
        Assert.Equal(executionId, candidate.Data.ExecutionId);
        Assert.Equal(engineerAssignment.AssignmentId, candidate.Data.AssignmentId);
        Assert.Equal(engineerAssignment.EmployeeId, candidate.Data.EmployeeId);
        Assert.Equal(IncidentPilotApplicationHost.Scope.RepositoryId, candidate.Data.RepositoryId);
        Assert.Equal(IncidentPilotApplicationHost.Scope.EngineerWorkspaceId, candidate.Data.WorkspaceId);
        Assert.Equal(IncidentPilotApplicationHost.Scope.RepositoryRevision, candidate.Data.BaseRevision);

        var qaAssignment = Assert.Single(assignments, item => item.AgentKey == "QAEngineer");
        var evidence = services.GetRequiredService<IndependentQaService>()
            .GetVerifiedEvidence(executionId, qaAssignment.AssignmentId);
        Assert.NotNull(evidence);
        Assert.Equal(qaAssignment.EmployeeId, evidence.QaEmployeeId);
        Assert.Equal(IncidentPilotApplicationHost.Scope.QaWorkspaceId, evidence.QaWorkspaceId);
        Assert.Equal(executionId, evidence.Target.ExecutionId);
        var qaRecord = services.GetRequiredService<IndependentQaService>()
            .FindRecord(executionId, qaAssignment.AssignmentId);
        Assert.NotNull(qaRecord);
        Assert.Equal(candidate.Data.AfterSha256, qaRecord.Report.MaterializedContentSha256);
        Assert.Equal(candidate.EvidenceSha256, qaRecord.Report.CandidateEvidenceSha256);
        Assert.Equal(qaRecord.Report.MaterializedRevision, evidence.Target.CandidateRevision);
        Assert.NotEqual(candidate.Data.AfterSha256, evidence.Target.CandidateRevision);
        Assert.NotEqual(candidate.EvidenceSha256, evidence.Target.CandidateRevision);

        using var assessmentResponse = await client.GetAsync(
            $"/test/incidents/{executionId}/assessment",
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, assessmentResponse.StatusCode);
        var assessment = await assessmentResponse.Content
            .ReadFromJsonAsync<IncidentPilotAssessment>(TestContext.Current.CancellationToken);
        Assert.NotNull(assessment);
        Assert.Equal(observation, assessment.Triage.Observation);
        Assert.Equal(WorkAssessmentDisposition.CriteriaSatisfied, assessment.Assessment!.Disposition);
        Assert.Equal(evidence.Target, assessment.ApprovalTarget);
        Assert.Equal(evidence.Target, assessment.Assessment.Target);
        Assert.Equal(evidence.QaAssignmentId, assessment.Assessment.QaAssignmentId);
        Assert.Equal(evidence.ValidationInvocationId, assessment.Assessment.ValidationInvocationId);

        var audit = services.GetRequiredService<IToolAuditJournal>().GetEntries();
        AssertDiagnosticAudit(audit, executionId, assignments[0]);
        AssertCandidateAudit(audit, executionId, engineerAssignment, candidate);
        AssertQaAudit(audit, executionId, qaAssignment, evidence);
        Assert.Equal(1, host.ValidationTerminal!.Calls);
        Assert.Equal(2, host.ModelCalls["CTO"]);
        Assert.Equal(2, host.ModelCalls["SRE"]);
        Assert.Equal(3, host.ModelCalls["SoftwareEngineer"]);
        Assert.Equal(3, host.ModelCalls["QAEngineer"]);

        var forgedTargets = new[]
        {
            evidence.Target with { BaseRevision = new string('d', 40) },
            evidence.Target with { CandidateRevision = new string('d', 40) },
            evidence.Target with { EvidenceSha256 = new string('d', 64) },
            evidence.Target with { ExecutionId = Guid.NewGuid() },
            evidence.Target with { RepositoryId = "other-repository" }
        };
        foreach (var forged in forgedTargets)
        {
            using var denied = await client.PostAsJsonAsync(
                "/test/approvals", forged, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, denied.StatusCode);
        }

        using var create = await client.PostAsJsonAsync(
            "/test/approvals", assessment.ApprovalTarget,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var pending = await create.Content.ReadFromJsonAsync<HumanApproval>(
            TestContext.Current.CancellationToken);
        Assert.NotNull(pending);
        Assert.Equal(HumanApprovalStatus.Pending, pending.Status);
        Assert.Equal(evidence.Target, pending.Target);
        Assert.Equal(LocalOperatorAuthenticationHandler.OperatorSubject, pending.RequestedBy);
        Assert.Null(pending.ApprovedBy);

        var approvalPath = $"/test/approvals/{pending.ApprovalId}";
        using var approve = await client.PostAsJsonAsync(
            approvalPath + "/approve", evidence.Target,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        var approved = await approve.Content.ReadFromJsonAsync<HumanApproval>(
            TestContext.Current.CancellationToken);
        Assert.NotNull(approved);
        Assert.Equal(HumanApprovalStatus.Approved, approved.Status);
        Assert.Equal(pending.ActionId, approved.ActionId);
        Assert.Equal(LocalOperatorAuthenticationHandler.OperatorSubject, approved.ApprovedBy);

        using var handoff = await client.PostAsJsonAsync(
            approvalPath + "/handoff", evidence.Target,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, handoff.StatusCode);
        var consumed = await handoff.Content.ReadFromJsonAsync<HumanApproval>(
            TestContext.Current.CancellationToken);
        Assert.NotNull(consumed);
        Assert.Equal(HumanApprovalStatus.Consumed, consumed.Status);
        Assert.Equal(pending.ActionId, consumed.ActionId);

        using var replay = await client.PostAsJsonAsync(
            approvalPath + "/handoff", evidence.Target,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, replay.StatusCode);
        Assert.Equal(0, host.ProviderGuard.RequestCount);
        Assert.Equal(0, host.OllamaTerminal.SendCount);
        Assert.DoesNotContain(services.GetRequiredService<IToolAuditJournal>().GetEntries(),
            entry => entry.ToolName.Contains("Deploy", StringComparison.OrdinalIgnoreCase) ||
                     entry.ToolName.Contains("Release", StringComparison.OrdinalIgnoreCase));
        Assert.False(store.GetWorkItem(executionId)!.Work.IsAccepted);
    }

    [Fact]
    public async Task MissingObservationStopsIntegratedDelegationBeforeModelDispatch()
    {
        await using var host = IncidentPilotApplicationHost.Create(
            returnMissingObservation: true,
            provideReader: true,
            replies: IncidentPilotApplicationHost.PositiveReplies());
        using var client = host.CreateOperatorClient();

        using var response = await client.PostAsJsonAsync(
            "/test/cto/delegate",
            new DelegationRequest("Investigate the synthetic incident."),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(1, host.Reader!.Calls);
        Assert.All(host.ModelCalls.Values, count => Assert.Equal(0, count));
        var lifecycle = Assert.Single(host.Factory.Services
            .GetRequiredService<IExecutionLifecycleStore>().GetAll());
        Assert.Equal(ExecutionLifecycleStatus.Failed, lifecycle.State.Status);
        var work = host.Factory.Services.GetRequiredService<IExecutionLifecycleStore>()
            .GetWorkItem(lifecycle.State.ExecutionId);
        Assert.NotNull(work);
        Assert.False(work.Work.PlanRecorded);
        Assert.Empty(work.Work.Assignments);
    }

    [Fact]
    public async Task IncorrectCtoAssignmentOrderIsRejectedBeforeEmployeeDispatch()
    {
        var wrongPlan = IncidentPilotApplicationHost.CreatePlan(
            "SRE", "QAEngineer", "SoftwareEngineer");
        await using var host = IncidentPilotApplicationHost.Create(
            replies: IncidentPilotApplicationHost.PlanOnlyReplies(wrongPlan));
        using var client = host.CreateOperatorClient();

        using var response = await client.PostAsJsonAsync(
            "/test/cto/delegate",
            new DelegationRequest("Investigate the synthetic incident."),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(1, host.Reader!.Calls);
        Assert.Equal(1, host.ModelCalls["CTO"]);
        Assert.All(host.ModelCalls.Where(pair => pair.Key != "CTO"), pair =>
            Assert.Equal(0, pair.Value));
        var lifecycle = Assert.Single(host.Factory.Services
            .GetRequiredService<IExecutionLifecycleStore>().GetAll());
        var work = host.Factory.Services.GetRequiredService<IExecutionLifecycleStore>()
            .GetWorkItem(lifecycle.State.ExecutionId);
        Assert.NotNull(work);
        Assert.False(work.Work.PlanRecorded);
        Assert.Empty(work.Work.Assignments);
    }

    [Fact]
    public async Task CompletionTextWithoutRequiredSreToolEvidenceFailsTheAssignment()
    {
        await using var host = IncidentPilotApplicationHost.Create(
            replies: IncidentPilotApplicationHost.SreWithoutToolReplies());
        using var client = host.CreateOperatorClient();

        using var response = await client.PostAsJsonAsync(
            "/test/cto/delegate",
            new DelegationRequest("Investigate the synthetic incident."),
            TestContext.Current.CancellationToken);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken));
        var executionId = document.RootElement.GetProperty("executionId").GetGuid();
        Assert.Equal("Failed", document.RootElement.GetProperty("status").GetString());
        var work = host.Factory.Services.GetRequiredService<IExecutionLifecycleStore>()
            .GetWorkItem(executionId)!;
        var assignments = work.Work.Assignments.OrderBy(item => item.Sequence).ToArray();
        Assert.Equal(new[] { "SRE", "SoftwareEngineer", "QAEngineer" },
            assignments.Select(item => item.AgentKey));
        Assert.Equal(new[] { WorkAssignmentStatus.Failed, WorkAssignmentStatus.NotExecuted,
            WorkAssignmentStatus.NotExecuted }, assignments.Select(item => item.Status));
        Assert.Equal(0, host.ModelCalls["SoftwareEngineer"]);
        Assert.Equal(0, host.ModelCalls["QAEngineer"]);
        Assert.DoesNotContain(host.Factory.Services.GetRequiredService<IToolAuditJournal>()
            .GetEntries(), entry => entry.ToolName == ResourceReadOperation.ReadWebsiteDiagnostics.ToString());
    }

    [Fact]
    public async Task SreCannotSubstituteACallerSelectedWebsiteForApprovedEvidence()
    {
        await using var host = IncidentPilotApplicationHost.Create(
            replies: IncidentPilotApplicationHost.SreEvidenceSubstitutionReplies());
        using var client = host.CreateOperatorClient();

        using var response = await client.PostAsJsonAsync(
            "/test/cto/delegate",
            new DelegationRequest("Investigate the synthetic incident."),
            TestContext.Current.CancellationToken);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken));
        var executionId = body.RootElement.GetProperty("executionId").GetGuid();

        Assert.Equal("Failed", body.RootElement.GetProperty("status").GetString());
        Assert.Equal(1, host.Reader!.Calls);
        Assert.Null(host.Factory.Services.GetRequiredService<EngineeringWorkspaceService>()
            .FindCandidate(executionId));
        Assert.Equal(0, host.ModelCalls["SoftwareEngineer"]);
        Assert.Equal(0, host.ModelCalls["QAEngineer"]);
        Assert.Contains(host.Factory.Services.GetRequiredService<IToolAuditJournal>()
            .GetEntries(), entry => entry.ToolName ==
                ResourceReadOperation.ReadWebsiteDiagnostics.ToString() &&
                entry.Outcome == ToolAuditOutcome.Denied);
    }

    [Fact]
    public async Task MissingEngineeringCandidateStopsBeforeIndependentQaDispatch()
    {
        await using var host = IncidentPilotApplicationHost.Create(
            replies: IncidentPilotApplicationHost.EngineerWithoutToolReplies());
        using var client = host.CreateOperatorClient();

        using var response = await client.PostAsJsonAsync(
            "/test/cto/delegate",
            new DelegationRequest("Investigate the synthetic incident."),
            TestContext.Current.CancellationToken);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken));
        var executionId = body.RootElement.GetProperty("executionId").GetGuid();

        Assert.Equal("Failed", body.RootElement.GetProperty("status").GetString());
        var assignments = host.Factory.Services.GetRequiredService<IExecutionLifecycleStore>()
            .GetWorkItem(executionId)!.Work.Assignments.OrderBy(item => item.Sequence).ToArray();
        Assert.Equal(new[] { "SRE", "SoftwareEngineer", "QAEngineer" },
            assignments.Select(item => item.AgentKey));
        Assert.Equal(new[] { WorkAssignmentStatus.Completed, WorkAssignmentStatus.Failed,
            WorkAssignmentStatus.NotExecuted }, assignments.Select(item => item.Status));
        Assert.Null(host.Factory.Services.GetRequiredService<EngineeringWorkspaceService>()
            .FindCandidate(executionId));
        Assert.Equal(1, host.ModelCalls["SoftwareEngineer"]);
        Assert.Equal(0, host.ModelCalls["QAEngineer"]);
    }

    [Theory]
    [InlineData(1, CriterionVerificationOutcome.Passed, WorkAssessmentDisposition.Rejected)]
    [InlineData(0, CriterionVerificationOutcome.Unverified, WorkAssessmentDisposition.Blocked)]
    public async Task FailedOrUnverifiedQaCannotAuthorizeApproval(
        int exitCode,
        CriterionVerificationOutcome criterionOutcome,
        WorkAssessmentDisposition expected)
    {
        await using var host = IncidentPilotApplicationHost.Create(
            replies: IncidentPilotApplicationHost.PositiveReplies(),
            validationExitCode: exitCode,
            validationOutcome: criterionOutcome);
        using var client = host.CreateOperatorClient();

        using var delegation = await client.PostAsJsonAsync(
            "/test/cto/delegate",
            new DelegationRequest("Investigate the synthetic incident."),
            TestContext.Current.CancellationToken);
        using var result = JsonDocument.Parse(await delegation.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken));
        var executionId = result.RootElement.GetProperty("executionId").GetGuid();
        using var response = await client.GetAsync(
            $"/test/incidents/{executionId}/assessment",
            TestContext.Current.CancellationToken);
        var assessment = await response.Content.ReadFromJsonAsync<IncidentPilotAssessment>(
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(assessment);
        Assert.Equal(expected, assessment.Assessment!.Disposition);
        Assert.Null(assessment.ApprovalTarget);
        Assert.NotNull(assessment.Assessment.Target);
        using var denied = await client.PostAsJsonAsync(
            "/test/approvals", assessment.Assessment.Target,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, denied.StatusCode);
    }

    [Fact]
    public async Task UnauthenticatedOperatorCannotStartIncidentOrCreateApproval()
    {
        await using var host = IncidentPilotApplicationHost.Create(
            replies: IncidentPilotApplicationHost.PositiveReplies());
        using var client = host.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        using var delegation = await client.PostAsJsonAsync(
            "/test/cto/delegate",
            new DelegationRequest("Investigate the synthetic incident."),
            TestContext.Current.CancellationToken);
        using var approval = await client.PostAsJsonAsync(
            "/test/approvals",
            IncidentPilotApplicationHost.ForgedTarget(Guid.NewGuid()),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, delegation.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, approval.StatusCode);
        Assert.Empty(host.Factory.Services.GetRequiredService<IExecutionLifecycleStore>().GetAll());
        Assert.All(host.ModelCalls.Values, count => Assert.Equal(0, count));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task DefaultAndPartialPilotConfigurationFailClosed(
        bool provideScope,
        bool provideReader)
    {
        await using var host = IncidentPilotApplicationHost.Create(
            provideScope: provideScope,
            provideReader: provideReader,
            provideFile: false,
            provideValidationTerminal: false,
            replies: IncidentPilotApplicationHost.PositiveReplies());
        var coordinator = host.Factory.Services.GetRequiredService<IncidentPilotCoordinator>();
        Assert.False(coordinator.IsConfigured);
        Assert.Equal(provideReader, coordinator.RequiresIntegratedHandoff);

        using var client = host.CreateOperatorClient();
        using var assessment = await client.GetAsync(
            "/test/incidents/00000000-0000-0000-0000-000000000001/assessment",
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, assessment.StatusCode);

        if (provideReader)
        {
            using var delegation = await client.PostAsJsonAsync(
                "/test/cto/delegate",
                new DelegationRequest("Integrated handoff requires complete pilot configuration."),
                TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, delegation.StatusCode);
            Assert.All(host.ModelCalls.Values, count => Assert.Equal(0, count));
        }
        else
        {
            Assert.False(coordinator.RequiresIntegratedHandoff);
        }
    }

    private static void AssertDiagnosticAudit(
        IReadOnlyList<ToolAuditEntry> audit,
        Guid executionId,
        WorkAssignment assignment)
    {
        var entries = audit.Where(entry =>
            entry.ToolName == ResourceReadOperation.ReadWebsiteDiagnostics.ToString() &&
            entry.ExecutionId == executionId).ToArray();
        Assert.Equal(2, entries.Length);
        Assert.Equal(new[] { ToolAuditOutcome.Authorized, ToolAuditOutcome.Completed },
            entries.Select(entry => entry.Outcome));
        Assert.All(entries, entry =>
        {
            Assert.Equal(assignment.AssignmentId, entry.AssignmentId);
            Assert.Equal(assignment.EmployeeId, entry.EmployeeId);
            Assert.Equal("SRE", entry.AgentKey);
            Assert.Equal(IncidentPilotApplicationHost.Scope.OrganizationId, entry.OrganizationId);
            Assert.Equal(IncidentPilotApplicationHost.Scope.WebsiteId, entry.ResourceId);
        });
        Assert.Equal(entries[0].InvocationId, entries[1].InvocationId);
    }

    private static void AssertCandidateAudit(
        IReadOnlyList<ToolAuditEntry> audit,
        Guid executionId,
        WorkAssignment assignment,
        EngineeringCandidate candidate)
    {
        var entries = audit.Where(entry =>
            entry.ExecutionId == executionId &&
            entry.AssignmentId == assignment.AssignmentId &&
            entry.ToolName == "ApplyIsolatedRemediation").ToArray();
        Assert.Equal(2, entries.Length);
        Assert.Equal(new[] { ToolAuditOutcome.Authorized, ToolAuditOutcome.Completed },
            entries.Select(entry => entry.Outcome));
        Assert.All(entries, entry =>
        {
            Assert.Equal("SoftwareEngineer", entry.AgentKey);
            Assert.Equal(assignment.EmployeeId, entry.EmployeeId);
            Assert.Equal(IncidentPilotApplicationHost.Scope.EngineerWorkspaceId, entry.ResourceId);
        });
        Assert.Equal(candidate.Data.InvocationId, entries[0].InvocationId);
        Assert.Equal(entries[0].InvocationId, entries[1].InvocationId);
    }

    private static void AssertQaAudit(
        IReadOnlyList<ToolAuditEntry> audit,
        Guid executionId,
        WorkAssignment assignment,
        IndependentQaEvidence evidence)
    {
        var entries = audit.Where(entry => entry.InvocationId == evidence.ValidationInvocationId)
            .ToArray();
        Assert.Equal(2, entries.Length);
        Assert.Equal(new[] { ToolAuditOutcome.Authorized, ToolAuditOutcome.Completed },
            entries.Select(entry => entry.Outcome));
        Assert.All(entries, entry =>
        {
            Assert.Equal(executionId, entry.ExecutionId);
            Assert.Equal(assignment.AssignmentId, entry.AssignmentId);
            Assert.Equal(assignment.EmployeeId, entry.EmployeeId);
            Assert.Equal("QAEngineer", entry.AgentKey);
            Assert.Equal(IncidentPilotApplicationHost.Scope.QaWorkspaceId, entry.ResourceId);
            Assert.Equal(WorkspaceCheckOperation.RunIndependentValidation.ToString(), entry.ToolName);
        });
    }
}

internal sealed class IncidentPilotApplicationHost(
    WebApplicationFactory<Program> factory,
    ExternalProviderRequestGuard providerGuard,
    SyntheticOllamaTerminalHandler ollamaTerminal,
    SyntheticIncidentObservationReader? reader,
    SyntheticCandidateValidationTerminal? validationTerminal,
    ConcurrentDictionary<string, int> modelCalls,
    ConcurrentDictionary<string, ConcurrentQueue<string>> modelInputs,
    AdjustableTimeProvider clock) : IAsyncDisposable
{
    internal static readonly DateTimeOffset Now =
        new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
    internal const string OperatorSubject = "local-human-operator";
    internal const string Revision = "0123456789abcdef0123456789abcdef01234567";
    internal static readonly PilotResourceScope Scope = new(
        "synthetic-organization", "synthetic-site", "synthetic-repository",
        Revision, "synthetic-engineering-workspace", "synthetic-qa-workspace");

    internal static IncidentObservation CreateObservation(
        Guid? observationId = null,
        WebsiteObservationOutcome outcome = WebsiteObservationOutcome.Degraded,
        DateTimeOffset? observedAt = null,
        string? organizationId = null,
        string? websiteId = null) => new(
        Guid.Parse("b8a4d3ed-5f3f-4f0e-a4df-f6a0ab80f2f5"),
        observationId ?? Guid.Parse("4fa5a0ec-3bb1-4e82-8f3f-8cb7f405d4d8"),
        organizationId ?? Scope.OrganizationId,
        websiteId ?? Scope.WebsiteId,
        observedAt ?? Now.AddMinutes(-1),
        outcome);

    internal static DelegationPlan CreatePlan(params string[] roles) => new(
        "Investigate the synthetic pilot incident.",
        "Use the required bounded engineering workflow.",
        roles.Length > 0,
        roles.Select((role, index) => new EmployeeAssignment(
            index + 1,
            role,
            $"Synthetic {role} assignment",
            $"Perform the bounded synthetic {role} step.",
            [$"Record synthetic {role} evidence"],
            ["Do not modify production or deploy"])).ToArray());

    internal static HumanApprovalTarget ForgedTarget(Guid executionId) => new(
        HumanApprovalTarget.ReleaseHandoffAction,
        Scope.OrganizationId,
        executionId,
        Scope.RepositoryId,
        Scope.RepositoryRevision,
        new string('b', 40),
        new string('c', 64));

    internal static IReadOnlyDictionary<string, IReadOnlyList<ChatResponse>> PositiveReplies(
        DelegationPlan? plan = null) => new Dictionary<string, IReadOnlyList<ChatResponse>>
    {
        ["CTO"] =
        [
            Text(JsonSerializer.Serialize(plan ?? CreatePlan("SRE", "SoftwareEngineer", "QAEngineer"))),
            Text("Synthetic CTO assessment; no deployment authorized.")
        ],
        ["SRE"] = [Tool("ReadWebsiteDiagnostics"), Text("Synthetic SRE findings.")],
        ["SoftwareEngineer"] =
        [
            Tool("ReadApprovedEngineeringFile"),
            Tool("ApplyIsolatedRemediation", new Dictionary<string, object?>
            {
                ["expectedBaseSha256"] = EngineeringApplicationTestHost.CreateFile(Scope).ContentSha256,
                ["oldText"] = "old",
                ["newText"] = "new"
            }),
            Text("Synthetic isolated candidate created.")
        ],
        ["QAEngineer"] =
        [
            Tool("ReadIndependentCandidate"),
            Tool("RunIndependentCandidateValidation"),
            Text("Synthetic independent QA result.")
        ]
    };

    internal static IReadOnlyDictionary<string, IReadOnlyList<ChatResponse>> PlanOnlyReplies(
        DelegationPlan plan) => new Dictionary<string, IReadOnlyList<ChatResponse>>
    {
        ["CTO"] = [Text(JsonSerializer.Serialize(plan))]
    };

    internal static IReadOnlyDictionary<string, IReadOnlyList<ChatResponse>> SreWithoutToolReplies() =>
        new Dictionary<string, IReadOnlyList<ChatResponse>>
        {
            ["CTO"] =
            [
                Text(JsonSerializer.Serialize(CreatePlan("SRE", "SoftwareEngineer", "QAEngineer"))),
                Text("Synthetic assessment after an evidence failure.")
            ],
            ["SRE"] = [Text("Synthetic completion claim without tool evidence.")]
        };

    internal static IReadOnlyDictionary<string, IReadOnlyList<ChatResponse>>
        SreEvidenceSubstitutionReplies() => new Dictionary<string, IReadOnlyList<ChatResponse>>
        {
            ["CTO"] =
            [
                Text(JsonSerializer.Serialize(CreatePlan("SRE", "SoftwareEngineer", "QAEngineer"))),
                Text("Synthetic assessment after a rejected target substitution.")
            ],
            ["SRE"] = [Tool("ReadWebsiteDiagnostics",
                new Dictionary<string, object?> { ["websiteId"] = "synthetic-other-site" })]
        };

    internal static IReadOnlyDictionary<string, IReadOnlyList<ChatResponse>>
        EngineerWithoutToolReplies() => new Dictionary<string, IReadOnlyList<ChatResponse>>
        {
            ["CTO"] =
            [
                Text(JsonSerializer.Serialize(CreatePlan("SRE", "SoftwareEngineer", "QAEngineer"))),
                Text("Synthetic assessment after missing candidate evidence.")
            ],
            ["SRE"] = [Tool("ReadWebsiteDiagnostics"), Text("Synthetic SRE observation.")],
            ["SoftwareEngineer"] = [Text("Synthetic candidate completion claim without a tool.")]
        };

    private static ChatResponse Text(string value) =>
        new(new ChatMessage(ChatRole.Assistant, value));

    private static ChatResponse Tool(
        string name,
        IDictionary<string, object?>? arguments = null) => new(
        new ChatMessage(ChatRole.Assistant,
        [new FunctionCallContent(
            $"call-{name}",
            name,
            arguments ?? new Dictionary<string, object?>())]));

    internal static IncidentPilotApplicationHost Create(
        string provider = "Ollama",
        IReadOnlyDictionary<string, IReadOnlyList<ChatResponse>>? replies = null,
        IncidentObservation? observation = null,
        bool returnMissingObservation = false,
        bool provideScope = true,
        bool provideReader = true,
        bool provideFile = true,
        bool provideValidationTerminal = true,
        int validationExitCode = 0,
        CriterionVerificationOutcome validationOutcome = CriterionVerificationOutcome.Passed)
    {
        var guard = new ExternalProviderRequestGuard();
        var ollama = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        var reader = provideReader
            ? new SyntheticIncidentObservationReader(
                returnMissingObservation ? null : observation ?? CreateObservation())
            : null;
        var validation = provideValidationTerminal
            ? new SyntheticCandidateValidationTerminal(validationExitCode, validationOutcome)
            : null;
        var clock = new AdjustableTimeProvider(Now);
        var modelCalls = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        var modelInputs = new ConcurrentDictionary<string, ConcurrentQueue<string>>(StringComparer.Ordinal);
        var clients = CreateClients(
            replies ?? new Dictionary<string, IReadOnlyList<ChatResponse>>(),
            modelCalls,
            modelInputs);
        WebApplicationFactory<Program> factory;

        if (provider == "Ollama")
        {
            factory = OllamaTestHost.Create(
                "Development", OllamaTestHost.LocalSettings(), ollama);
        }
        else if (provider == "OpenAI")
        {
            var settings = SyntheticIntegrationTestHost.CreateSettings();
            settings["Inference:Provider"] = "OpenAI";
            factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                SyntheticIntegrationTestHost.Configure(builder, "Development", settings, guard));
        }
        else
        {
            throw new ArgumentOutOfRangeException(nameof(provider));
        }

        factory = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(clock);

            if (provider == "OpenAI")
            {
                var registration = Assert.Single(services,
                    descriptor => descriptor.ServiceType == typeof(TrustedRequestCostBoundPolicy));
                var policy = Assert.IsType<TrustedRequestCostBoundPolicy>(registration.ImplementationInstance);
                services.RemoveAll<TrustedRequestCostBoundPolicy>();
                services.AddSingleton(new TrustedRequestCostBoundPolicy(
                    policy.CalculationPolicy with
                    {
                        EffectiveFrom = Now.AddDays(-1),
                        ExpiresAt = Now.AddYears(1)
                    },
                    policy.Coverage with { ReviewedAtUtc = Now.AddDays(-1) }));
            }

            services.RemoveAll<ApprovedPilotResources>();
            services.AddSingleton(new ApprovedPilotResources(provideScope ? Scope : null));

            services.RemoveAll<ApprovedEngineeringFile>();
            if (provideFile)
            {
                services.AddSingleton(EngineeringApplicationTestHost.CreateFile(Scope));
            }

            services.RemoveAll<IWebsiteDiagnosticEvidenceReader>();
            if (reader is not null)
            {
                services.AddSingleton<IWebsiteDiagnosticEvidenceReader>(reader);
            }

            services.RemoveAll<ICandidateValidationTerminal>();
            if (validation is not null)
            {
                services.AddSingleton<ICandidateValidationTerminal>(validation);
            }

            foreach (var role in new[] { "CTO", "SRE", "SoftwareEngineer", "QAEngineer" })
            {
                services.RemoveAllKeyed<IChatClient>(role);
                services.AddKeyedSingleton<IChatClient>(role, (_, _) => clients[role].Object);
            }
        }));

        return new IncidentPilotApplicationHost(
            factory, guard, ollama, reader, validation, modelCalls, modelInputs, clock);
    }

    private static Dictionary<string, Mock<IChatClient>> CreateClients(
        IReadOnlyDictionary<string, IReadOnlyList<ChatResponse>> replies,
        ConcurrentDictionary<string, int> calls,
        ConcurrentDictionary<string, ConcurrentQueue<string>> inputs)
    {
        var clients = new Dictionary<string, Mock<IChatClient>>(StringComparer.Ordinal);
        foreach (var role in new[] { "CTO", "SRE", "SoftwareEngineer", "QAEngineer" })
        {
            var queue = new Queue<ChatResponse>(
                replies.TryGetValue(role, out var scripted) ? scripted : []);
            calls.TryAdd(role, 0);
            inputs.TryAdd(role, new ConcurrentQueue<string>());
            var mock = new Mock<IChatClient>();
            mock.Setup(client => client.GetResponseAsync(
                    It.IsAny<IEnumerable<ChatMessage>>(),
                    It.IsAny<ChatOptions?>(),
                    It.IsAny<CancellationToken>()))
                .Returns((IEnumerable<ChatMessage> messages,
                    ChatOptions? options,
                    CancellationToken cancellationToken) =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    calls.AddOrUpdate(role, 1, (_, value) => value + 1);
                    inputs[role].Enqueue(string.Join("\n",
                        messages.SelectMany(message => message.Contents)
                            .OfType<TextContent>()
                            .Select(content => content.Text)));
                    var reply = queue.Dequeue();
                    var function = reply.Messages.SelectMany(message => message.Contents)
                        .OfType<FunctionCallContent>().FirstOrDefault();
                    if (function is not null)
                    {
                        Assert.Contains(options?.Tools ?? [], tool => tool.Name == function.Name);
                    }
                    return Task.FromResult(reply);
                });
            clients.Add(role, mock);
        }
        return clients;
    }

    internal WebApplicationFactory<Program> Factory { get; } = factory;
    internal ExternalProviderRequestGuard ProviderGuard { get; } = providerGuard;
    internal SyntheticOllamaTerminalHandler OllamaTerminal { get; } = ollamaTerminal;
    internal SyntheticIncidentObservationReader? Reader { get; } = reader;
    internal SyntheticCandidateValidationTerminal? ValidationTerminal { get; } = validationTerminal;
    internal ConcurrentDictionary<string, int> ModelCalls { get; } = modelCalls;
    internal ConcurrentDictionary<string, ConcurrentQueue<string>> ModelInputs { get; } = modelInputs;
    internal AdjustableTimeProvider Clock { get; } = clock;

    internal HttpClient CreateOperatorClient() =>
        SyntheticIntegrationTestHost.CreateOperatorClient(Factory);

    public ValueTask DisposeAsync() => Factory.DisposeAsync();
}

internal sealed class SyntheticIncidentObservationReader(IncidentObservation? observation)
    : IWebsiteDiagnosticEvidenceReader
{
    internal IncidentObservation? Observation { get; set; } = observation;
    internal int Calls { get; private set; }
    internal string? LastOrganizationId { get; private set; }
    internal string? LastWebsiteId { get; private set; }
    internal Action? BeforeReturn { get; set; }

    public Task<IncidentObservation?> ReadLatestAsync(
        string organizationId,
        string websiteId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Calls++;
        LastOrganizationId = organizationId;
        LastWebsiteId = websiteId;
        BeforeReturn?.Invoke();
        return Task.FromResult(Observation);
    }
}

internal sealed class SyntheticCandidateValidationTerminal(
    int exitCode,
    CriterionVerificationOutcome outcome) : ICandidateValidationTerminal
{
    internal int Calls { get; private set; }

    public Task<CandidateValidationReport> ExecuteAsync(
        CandidateValidationPlan plan,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Calls++;
        return Task.FromResult(new CandidateValidationReport(
            new string('b', 40),
            plan.Candidate.EvidenceSha256,
            plan.Candidate.Data.AfterSha256,
            exitCode,
            "Synthetic validation log; no operational test was run.",
            plan.RequiredCriteria.Select(item => item with { Outcome = outcome })
                .ToImmutableArray()));
    }
}

internal sealed class AdjustableTimeProvider(DateTimeOffset utcNow) : TimeProvider
{
    private long _utcTicks = utcNow.UtcTicks;

    public override DateTimeOffset GetUtcNow() =>
        new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

    internal void Advance(TimeSpan duration) =>
        Interlocked.Add(ref _utcTicks, duration.Ticks);
}
