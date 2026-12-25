using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using AgentEvaluationTests.Infrastructure;
using Agents.WebAPI.Security;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Interfaces.Usage;
using Organization.Application.Runtime;
using Organization.Application.Security;
using Organization.Application.Services.Security;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.Resources;
using Organization.Domain.Security;
using Organization.Domain.WorkItems;

namespace AgentEvaluationTests.Security;

public sealed class HumanApprovalApplicationTests
{
    private static readonly PilotResourceScope Scope = new("synthetic-organization", "site", "repo", new string('a', 40), "engineering", "qa");
    private static readonly string[] Paths = ["", "/11111111-1111-1111-1111-111111111111/approve", "/11111111-1111-1111-1111-111111111111/reject", "/11111111-1111-1111-1111-111111111111/revoke", "/11111111-1111-1111-1111-111111111111/handoff"];

    public static TheoryData<string, string, bool> AuthenticationCases
    {
        get
        {
            var data = new TheoryData<string, string, bool>();
            foreach (var provider in new[] { "OpenAI", "Ollama" })
            foreach (var path in Paths)
            foreach (var invalid in new[] { false, true }) data.Add(provider, path, invalid);
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(AuthenticationCases))]
    public async Task EveryEndpointRequiresActualOperatorCredential(string provider, string suffix, bool invalid)
    {
        using var guard = new ExternalProviderRequestGuard();
        using var terminal = Terminal();
        await using var factory = Factory(provider, guard, terminal);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        if (invalid) client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Bearer " + new string('B', 64));
        var body = ForgedBody(Target(Guid.NewGuid()));
        using var response = await client.PostAsJsonAsync("/test/approvals" + suffix, body, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var entry = Assert.Single(factory.Services.GetRequiredService<IToolAuditJournal>().GetEntries());
        Assert.Equal("LocalOperatorAuthentication", entry.ToolName);
        Assert.Equal(ToolAuditOutcome.Denied, entry.Outcome);
        Assert.Equal("AuthenticationRequired", entry.Reason);
        Assert.Null(entry.Approval);
        Assert.DoesNotContain(factory.Services.GetRequiredService<IToolAuditJournal>().GetEntries(), e => e.ToolName == "HumanApproval");
        Assert.Null(entry.OrganizationId);
        Assert.Null(entry.EmployeeId);
        Assert.Null(entry.ExecutionId);
        Assert.Null(entry.AssignmentId);
        Assert.Null(entry.AgentKey);
        Assert.Equal(0, guard.RequestCount);
        Assert.Equal(0, terminal.SendCount);
    }

    [Theory]
    [InlineData("OpenAI")]
    [InlineData("Ollama")]
    public async Task DefaultScopeDeniesAuthenticatedForgedCreation(string provider)
    {
        using var guard = new ExternalProviderRequestGuard();
        using var terminal = Terminal();
        await using var factory = Factory(provider, guard, terminal);
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);
        Assert.Null(factory.Services.GetRequiredService<ApprovedPilotResources>().Scope);
        Assert.Null(factory.Services.GetService<HumanApprovalAuthority>());
        Assert.DoesNotContain(factory.Services.GetServices<AIFunction>(), function => function.Name.Contains("approval", StringComparison.OrdinalIgnoreCase));
        using var response = await client.PostAsJsonAsync("/test/approvals", ForgedBody(Target(Guid.NewGuid())), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var entry = Assert.Single(factory.Services.GetRequiredService<IToolAuditJournal>().GetEntries());
        Assert.Equal("ApprovalResourceAuthorityUnavailable", entry.Reason);
        Assert.Equal(ToolAuditOutcome.Denied, entry.Outcome);
        Assert.Equal(0, guard.RequestCount);
        Assert.Equal(0, terminal.SendCount);
    }

    [Theory]
    [InlineData("OpenAI")]
    [InlineData("Ollama")]
    public async Task ForgedBodyCannotCreateAnApprovedHandoff(string provider)
    {
        using var guard = new ExternalProviderRequestGuard();
        using var terminal = Terminal();
        await using var factory = Factory(provider, guard, terminal, approved: true);
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);
        var target = Seed(factory.Services);
        var body = ForgedBody(target);
        var forgedId = Guid.Parse(body["approvalId"]!.GetValue<string>());
        using var create = await client.PostAsJsonAsync("/test/approvals", body, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var approval = await create.Content.ReadFromJsonAsync<HumanApproval>(TestContext.Current.CancellationToken);
        Assert.NotNull(approval);
        Assert.Equal(HumanApprovalStatus.Pending, approval.Status);
        Assert.Null(approval.ApprovedBy);
        Assert.NotEqual(forgedId, approval.ApprovalId);
        using var handoff = await client.PostAsJsonAsync("/test/approvals/" + approval.ApprovalId + "/handoff", body, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, handoff.StatusCode);
        var entries = factory.Services.GetRequiredService<IToolAuditJournal>().GetEntries();
        Assert.Equal("ApprovalTransitionDenied", entries[^1].Reason);
        Assert.DoesNotContain(entries, e => e.Outcome == ToolAuditOutcome.Authorized);
        using var approve = await client.PostAsJsonAsync("/test/approvals/" + approval.ApprovalId + "/approve", target, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        Assert.Equal(0, guard.RequestCount);
        Assert.Equal(0, terminal.SendCount);
    }

    [Theory]
    [InlineData("OpenAI", "reject")]
    [InlineData("OpenAI", "revoke")]
    [InlineData("OpenAI", "handoff")]
    [InlineData("Ollama", "reject")]
    [InlineData("Ollama", "revoke")]
    [InlineData("Ollama", "handoff")]
    public async Task ActualEndpointsEnforceTransitionsAndExactOneTimeHandoff(string provider, string final)
    {
        using var guard = new ExternalProviderRequestGuard();
        using var terminal = Terminal();
        await using var factory = Factory(provider, guard, terminal, approved: true);
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);
        var services = factory.Services;
        Assert.Null(services.GetService<HumanApprovalAuthority>());
        var store = services.GetRequiredService<IExecutionLifecycleStore>();
        var target = Seed(services);
        var before = store.GetWorkItem(target.ExecutionId);
        var auditBefore = store.GetAuditTrail(target.ExecutionId);
        var usageBefore = services.GetRequiredService<IUsageRecorder>().GetRecords().ToArray();
        var financialBefore = services.GetRequiredService<IFinancialUsageRecorder>().GetFinancialSnapshot();
        using var create = await client.PostAsJsonAsync("/test/approvals", target, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var approval = await create.Content.ReadFromJsonAsync<HumanApproval>(TestContext.Current.CancellationToken);
        Assert.NotNull(approval);
        Assert.Equal(HumanApprovalStatus.Pending, approval.Status);
        Assert.Equal(target, approval.Target);
        Assert.Equal(LocalOperatorAuthenticationHandler.OperatorSubject, approval.RequestedBy);
        Assert.NotEqual(Guid.Empty, approval.ApprovalId);
        Assert.NotEqual(Guid.Empty, approval.ActionId);
        var prefix = "/test/approvals/" + approval.ApprovalId;
        if (final != "reject")
        {
            using var mismatch = await client.PostAsJsonAsync(prefix + "/approve", target with { CandidateRevision = new string('d', 40) }, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, mismatch.StatusCode);
            using var approve = await client.PostAsJsonAsync(prefix + "/approve", target, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
            var approved = await approve.Content.ReadFromJsonAsync<HumanApproval>(TestContext.Current.CancellationToken);
            Assert.Equal(HumanApprovalStatus.Approved, approved!.Status);
            Assert.Equal(approval.ExpiresAtUtc, approved.ExpiresAtUtc);
            using var wrongEvidence = await client.PostAsJsonAsync(prefix + "/handoff", target with { EvidenceSha256 = new string('d', 64) }, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, wrongEvidence.StatusCode);
        }
        using var finish = await client.PostAsJsonAsync(prefix + "/" + final, target, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, finish.StatusCode);
        var finished = await finish.Content.ReadFromJsonAsync<HumanApproval>(TestContext.Current.CancellationToken);
        Assert.Equal(final == "reject" ? HumanApprovalStatus.Rejected : final == "revoke" ? HumanApprovalStatus.Revoked : HumanApprovalStatus.Consumed, finished!.Status);
        using var replay = await client.PostAsJsonAsync(prefix + "/handoff", target, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, replay.StatusCode);
        var entries = services.GetRequiredService<IToolAuditJournal>().GetEntries();
        Assert.Equal(final == "handoff" ? 1 : 0, entries.Count(e => e.Outcome == ToolAuditOutcome.Authorized));
        Assert.All(entries, e => Assert.Equal(approval.ApprovalId, e.InvocationId));
        Assert.Equal(before, store.GetWorkItem(target.ExecutionId));
        Assert.Equal(auditBefore, store.GetAuditTrail(target.ExecutionId));
        Assert.Equal(usageBefore, services.GetRequiredService<IUsageRecorder>().GetRecords());
        var financialAfter = services.GetRequiredService<IFinancialUsageRecorder>().GetFinancialSnapshot();
        Assert.Equal(financialBefore.Records, financialAfter.Records);
        Assert.True(financialBefore.ConflictingRequestIds.SetEquals(financialAfter.ConflictingRequestIds));
        Assert.Equal(0, guard.RequestCount);
        Assert.Equal(0, terminal.SendCount);
    }

    [Fact]
    public async Task ApprovalEndpointsAreNotMappedOutsideDevelopment()
    {
        using var guard = new ExternalProviderRequestGuard();
        using var terminal = Terminal();
        await using var factory = Factory("OpenAI", guard, terminal, environment: "Production");
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);
        foreach (var suffix in Paths)
        {
            using var response = await client.PostAsJsonAsync("/test/approvals" + suffix, Target(Guid.NewGuid()), TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        Assert.Equal(0, guard.RequestCount);
        Assert.Equal(0, terminal.SendCount);
    }

    private static JsonObject ForgedBody(HumanApprovalTarget target)
    {
        var body = JsonSerializerToNode(target);
        body["requestedBy"] = LocalOperatorAuthenticationHandler.OperatorSubject;
        body["approvedBy"] = LocalOperatorAuthenticationHandler.OperatorSubject;
        body["status"] = "Approved";
        body["approvalId"] = Guid.NewGuid().ToString();
        return body;
    }

    private static JsonObject JsonSerializerToNode(HumanApprovalTarget target) =>
        System.Text.Json.JsonSerializer.SerializeToNode(target)!.AsObject();

    private static HumanApprovalTarget Target(Guid id) => new(HumanApprovalTarget.ReleaseHandoffAction, Scope.OrganizationId, id, Scope.RepositoryId, Scope.RepositoryRevision, new string('b', 40), new string('c', 64));

    private static HumanApprovalTarget Seed(IServiceProvider services)
    {
        var directory = services.GetRequiredService<EmployeeDirectory>();
        var store = services.GetRequiredService<IExecutionLifecycleStore>();
        var id = Guid.NewGuid();
        store.Start(id, AdvisoryExecutionPurpose.Delegation, new WorkItemSeed(Scope.OrganizationId, "synthetic") { ResourceScope = Scope }, new AdvisoryExecutionOrigin(LocalOperatorAuthenticationHandler.OperatorSubject, AdvisoryExecutionPurpose.Delegation));
        var assignments = new[] { "SoftwareEngineer", "QAEngineer" }.Select((role, i) => new WorkAssignment(Guid.NewGuid(), i + 1, directory.RequireActive("CTO").Id, directory.RequireActive(role).Id, role, "Synthetic", "Synthetic", ["criterion"], [], WorkAssignmentStatus.Planned)).ToArray();
        store.RecordPlan(id, assignments);
        foreach (var assignment in assignments)
        {
            store.StartAssignment(id, assignment.AssignmentId);
            store.FinishAssignment(id, assignment.AssignmentId, WorkAssignmentStatus.Completed);
        }
        store.Transition(id, ExecutionLifecycleStatus.Completed, ExecutionLifecycleReason.AdvisoryCompleted);
        return Target(id);
    }

    private static SyntheticOllamaTerminalHandler Terminal() => new((_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));

    private static WebApplicationFactory<Program> Factory(string provider, ExternalProviderRequestGuard guard, SyntheticOllamaTerminalHandler terminal, bool approved = false, string environment = "Development")
    {
        WebApplicationFactory<Program> factory;
        if (provider == "Ollama") factory = OllamaTestHost.Create(environment, OllamaTestHost.LocalSettings(), terminal);
        else
        {
            var settings = SyntheticIntegrationTestHost.CreateSettings();
            settings["Inference:Provider"] = "OpenAI";
            factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => SyntheticIntegrationTestHost.Configure(builder, environment, settings, guard));
        }
        return approved ? factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ApprovedPilotResources>();
            services.AddSingleton(new ApprovedPilotResources(Scope));
        })) : factory;
    }
}
