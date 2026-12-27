using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AgentEvaluationTests.Infrastructure;
using Agents.WebAPI.Security;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Runtime;
using Organization.Application.Security;
using Organization.Application.Services.Incidents;
using Organization.Application.Services.Security;
using Organization.Contracts.Models.Delegation;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.Security;
using Organization.Domain.WorkItems;

namespace AgentEvaluationTests.Security;

public sealed class IncidentPilotApprovalTests
{
    [Fact]
    public async Task StandaloneApprovalRemainsAvailableWithoutPilotAdapters()
    {
        await using var host = IncidentPilotApplicationHost.Create(
            provideScope: true,
            provideReader: false,
            provideFile: false,
            provideValidationTerminal: false);
        var coordinator = host.Factory.Services.GetRequiredService<IncidentPilotCoordinator>();
        Assert.False(coordinator.RequiresIntegratedHandoff);
        Assert.False(coordinator.IsConfigured);
        using var client = host.CreateOperatorClient();
        var target = await CreateCompletedTargetAsync(host, bindIncident: false);

        using var response = await client.PostAsJsonAsync(
            "/test/approvals", target, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var approval = await response.Content.ReadFromJsonAsync<HumanApproval>(
            TestContext.Current.CancellationToken);
        Assert.NotNull(approval);
        Assert.Equal(HumanApprovalStatus.Pending, approval.Status);
        Assert.Null(approval.ApprovedBy);
        Assert.Equal(target, approval.Target);
    }

    [Fact]
    public async Task PartialPilotConfigurationDeniesIntegratedApproval()
    {
        await using var host = IncidentPilotApplicationHost.Create(
            provideScope: true,
            provideReader: true,
            provideFile: false,
            provideValidationTerminal: false);
        Assert.True(host.Factory.Services.GetRequiredService<IncidentPilotCoordinator>()
            .RequiresIntegratedHandoff);
        Assert.False(host.Factory.Services.GetRequiredService<IncidentPilotCoordinator>().IsConfigured);
        using var client = host.CreateOperatorClient();
        var target = await CreateCompletedTargetAsync(host, bindIncident: false);

        using var response = await client.PostAsJsonAsync(
            "/test/approvals", target, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("ApprovalVerifiedAssessmentRequired", LastApprovalDenial(host));
    }

    [Fact]
    public async Task MissingIncidentBindingDeniesApprovalDespiteCompletedDelegation()
    {
        await using var host = IncidentPilotApplicationHost.Create();
        using var client = host.CreateOperatorClient();
        var target = await CreateCompletedTargetAsync(host, bindIncident: false);

        using var response = await client.PostAsJsonAsync(
            "/test/approvals", target, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("ApprovalVerifiedAssessmentRequired", LastApprovalDenial(host));
    }

    [Fact]
    public async Task MissingRequiredIncidentStagesBlockCtoAssessmentAndApproval()
    {
        await using var host = IncidentPilotApplicationHost.Create();
        using var client = host.CreateOperatorClient();
        var target = await CreateCompletedTargetAsync(host, bindIncident: true);

        var assessment = host.Factory.Services.GetRequiredService<IncidentPilotCoordinator>()
            .Assess(target.ExecutionId);
        Assert.NotNull(assessment);
        Assert.Null(assessment.Assessment);
        Assert.Null(assessment.ApprovalTarget);
        Assert.Equal("IncidentStageEvidenceIncomplete", assessment.Reason);

        using var response = await client.PostAsJsonAsync(
            "/test/approvals", target, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("ApprovalVerifiedAssessmentRequired", LastApprovalDenial(host));
    }

    [Fact]
    public async Task AssessmentIsRecheckedBeforeApprovalTransition()
    {
        await using var host = IncidentPilotApplicationHost.Create(
            replies: IncidentPilotApplicationHost.PositiveReplies());
        using var client = host.CreateOperatorClient();
        var target = await RunSuccessfulExecutionAsync(host, client);
        using var create = await client.PostAsJsonAsync(
            "/test/approvals", target, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var approval = await create.Content.ReadFromJsonAsync<HumanApproval>(
            TestContext.Current.CancellationToken);
        Assert.NotNull(approval);
        Assert.Equal(HumanApprovalStatus.Pending, approval.Status);

        InvalidateQaAudit(host, target.ExecutionId);
        using var denied = await client.PostAsJsonAsync(
            $"/test/approvals/{approval.ApprovalId}/approve",
            target,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, denied.StatusCode);
        Assert.Equal("ApprovalVerifiedAssessmentRequired", LastApprovalDenial(host));
    }

    [Fact]
    public async Task AssessmentIsRecheckedBeforeHandoffTransition()
    {
        await using var host = IncidentPilotApplicationHost.Create(
            replies: IncidentPilotApplicationHost.PositiveReplies());
        using var client = host.CreateOperatorClient();
        var target = await RunSuccessfulExecutionAsync(host, client);
        using var create = await client.PostAsJsonAsync(
            "/test/approvals", target, TestContext.Current.CancellationToken);
        var approval = await create.Content.ReadFromJsonAsync<HumanApproval>(
            TestContext.Current.CancellationToken);
        Assert.NotNull(approval);
        using var approve = await client.PostAsJsonAsync(
            $"/test/approvals/{approval.ApprovalId}/approve",
            target,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);

        InvalidateQaAudit(host, target.ExecutionId);
        using var denied = await client.PostAsJsonAsync(
            $"/test/approvals/{approval.ApprovalId}/handoff",
            target,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, denied.StatusCode);
        Assert.Equal("ApprovalVerifiedAssessmentRequired", LastApprovalDenial(host));
        Assert.DoesNotContain(host.Factory.Services.GetRequiredService<IToolAuditJournal>()
            .GetEntries(), entry => entry.Outcome == ToolAuditOutcome.Authorized &&
                                    entry.Approval?.Status == HumanApprovalStatus.Consumed);
    }

    [Fact]
    public async Task ApprovalExpiryRevocationAndReplayRemainEnforced()
    {
        await using var host = IncidentPilotApplicationHost.Create(
            provideScope: true,
            provideReader: false,
            provideFile: false,
            provideValidationTerminal: false);
        using var client = host.CreateOperatorClient();
        var target = await CreateCompletedTargetAsync(host, bindIncident: false);
        using var create = await client.PostAsJsonAsync(
            "/test/approvals", target, TestContext.Current.CancellationToken);
        var pending = await create.Content.ReadFromJsonAsync<HumanApproval>(
            TestContext.Current.CancellationToken);
        Assert.NotNull(pending);
        Assert.Equal(host.Clock.GetUtcNow().Add(HumanApprovalAuthority.ApprovalLifetime),
            pending.ExpiresAtUtc);

        using var approve = await client.PostAsJsonAsync(
            $"/test/approvals/{pending.ApprovalId}/approve",
            target,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        var approved = await approve.Content.ReadFromJsonAsync<HumanApproval>(
            TestContext.Current.CancellationToken);
        Assert.NotNull(approved);
        Assert.Equal(LocalOperatorAuthenticationHandler.OperatorSubject, approved.ApprovedBy);

        using var revoke = await client.PostAsJsonAsync(
            $"/test/approvals/{pending.ApprovalId}/revoke",
            target,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        var revoked = await revoke.Content.ReadFromJsonAsync<HumanApproval>(
            TestContext.Current.CancellationToken);
        Assert.NotNull(revoked);
        Assert.Equal(HumanApprovalStatus.Revoked, revoked.Status);

        using var replay = await client.PostAsJsonAsync(
            $"/test/approvals/{pending.ApprovalId}/handoff",
            target,
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, replay.StatusCode);
        Assert.DoesNotContain(host.Factory.Services.GetRequiredService<IToolAuditJournal>()
            .GetEntries(), entry => entry.Outcome == ToolAuditOutcome.Authorized);
    }

    [Fact]
    public async Task ExpiredApprovalCannotBeAdvanced()
    {
        await using var host = IncidentPilotApplicationHost.Create(
            provideScope: true,
            provideReader: false,
            provideFile: false,
            provideValidationTerminal: false);
        using var client = host.CreateOperatorClient();
        var target = await CreateCompletedTargetAsync(host, bindIncident: false);
        using var create = await client.PostAsJsonAsync(
            "/test/approvals", target, TestContext.Current.CancellationToken);
        var pending = await create.Content.ReadFromJsonAsync<HumanApproval>(
            TestContext.Current.CancellationToken);
        Assert.NotNull(pending);
        host.Clock.Advance(HumanApprovalAuthority.ApprovalLifetime);

        using var approve = await client.PostAsJsonAsync(
            $"/test/approvals/{pending.ApprovalId}/approve",
            target,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, approve.StatusCode);
        Assert.Equal("ApprovalExpired", LastApprovalDenial(host));
    }

    [Fact]
    public async Task InvalidOperatorCredentialCannotCreateOrAdvanceApproval()
    {
        await using var host = IncidentPilotApplicationHost.Create(
            provideScope: true,
            provideReader: false,
            provideFile: false,
            provideValidationTerminal: false);
        var target = await CreateCompletedTargetAsync(host, bindIncident: false);
        using var client = host.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", new string('B', 64));

        using var response = await client.PostAsJsonAsync(
            "/test/approvals", target, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain(host.Factory.Services.GetRequiredService<IToolAuditJournal>()
            .GetEntries(), entry => entry.ToolName == "HumanApproval");
    }

    private static async Task<HumanApprovalTarget> RunSuccessfulExecutionAsync(
        IncidentPilotApplicationHost host,
        HttpClient client)
    {
        using var delegation = await client.PostAsJsonAsync(
            "/test/cto/delegate",
            new DelegationRequest("Complete the synthetic incident pilot."),
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, delegation.StatusCode);
        using var body = JsonDocument.Parse(await delegation.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken));
        var executionId = body.RootElement.GetProperty("executionId").GetGuid();
        using var response = await client.GetAsync(
            $"/test/incidents/{executionId}/assessment",
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var assessment = await response.Content.ReadFromJsonAsync<IncidentPilotAssessment>(
            TestContext.Current.CancellationToken);
        Assert.NotNull(assessment);
        Assert.NotNull(assessment.ApprovalTarget);
        Assert.Equal(WorkAssessmentDisposition.CriteriaSatisfied, assessment.Assessment!.Disposition);
        return assessment.ApprovalTarget;
    }

    private static async Task<HumanApprovalTarget> CreateCompletedTargetAsync(
        IncidentPilotApplicationHost host,
        bool bindIncident)
    {
        var services = host.Factory.Services;
        var store = services.GetRequiredService<IExecutionLifecycleStore>();
        var directory = services.GetRequiredService<EmployeeDirectory>();
        var executionId = Guid.NewGuid();
        var origin = new AdvisoryExecutionOrigin(
            LocalOperatorAuthenticationHandler.OperatorSubject,
            AdvisoryExecutionPurpose.Delegation);
        store.Start(
            executionId,
            AdvisoryExecutionPurpose.Delegation,
            new WorkItemSeed(IncidentPilotApplicationHost.Scope.OrganizationId,
                "Synthetic approval eligibility fixture")
            {
                ResourceScope = IncidentPilotApplicationHost.Scope
            },
            origin);

        if (bindIncident)
        {
            await services.GetRequiredService<IncidentPilotCoordinator>().AdmitAsync(
                executionId, origin, TestContext.Current.CancellationToken);
        }

        var roles = new[] { "SoftwareEngineer", "QAEngineer" };
        var assignments = roles.Select((role, index) => new WorkAssignment(
            Guid.NewGuid(),
            index + 1,
            directory.RequireActive("CTO").Id,
            directory.RequireActive(role).Id,
            role,
            $"Synthetic {role} work",
            "Perform bounded synthetic work",
            ["Record synthetic evidence"],
            [],
            WorkAssignmentStatus.Planned)).ToArray();
        store.RecordPlan(executionId, assignments);
        foreach (var assignment in assignments)
        {
            store.StartAssignment(executionId, assignment.AssignmentId);
            store.FinishAssignment(executionId, assignment.AssignmentId,
                WorkAssignmentStatus.Completed);
        }
        store.Transition(executionId, ExecutionLifecycleStatus.Completed,
            ExecutionLifecycleReason.AdvisoryCompleted);
        return IncidentPilotApplicationHost.ForgedTarget(executionId);
    }

    private static void InvalidateQaAudit(
        IncidentPilotApplicationHost host,
        Guid executionId)
    {
        var services = host.Factory.Services;
        var evidence = services.GetRequiredService<IndependentQaService>()
            .FindRecord(executionId,
                services.GetRequiredService<IExecutionLifecycleStore>()
                    .GetWorkItem(executionId)!.Work.Assignments
                    .Single(item => item.AgentKey == "QAEngineer").AssignmentId)!.Evidence;
        var successfulAudit = services.GetRequiredService<IToolAuditJournal>().GetEntries()
            .Single(entry => entry.InvocationId == evidence.ValidationInvocationId &&
                            entry.Outcome == ToolAuditOutcome.Completed);
        services.GetRequiredService<IToolAuditJournal>().Append(successfulAudit with
        {
            OccurredAtUtc = successfulAudit.OccurredAtUtc.AddSeconds(1)
        });
    }

    private static string LastApprovalDenial(IncidentPilotApplicationHost host) =>
        host.Factory.Services.GetRequiredService<IToolAuditJournal>().GetEntries()
            .Last(entry => entry.ToolName == "HumanApproval" &&
                           entry.Outcome == ToolAuditOutcome.Denied).Reason;
}
