using System.Net;
using System.Net.Http.Json;
using AgentEvaluationTests.Infrastructure;
using Agents.WebAPI.Security;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Runtime;
using Organization.Application.Security;
using Organization.Application.Services.Security;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.Resources;
using Organization.Domain.Security;
using Organization.Domain.WorkItems;
using Organization.Infrastructure.Security;

namespace AgentEvaluationTests.Security;

public sealed class SecurityAuditApplicationTests
{
    private static readonly PilotResourceScope Scope = new("synthetic-organization", "site", "repo", new string('a', 40), "engineering", "qa");

    [Theory]
    [InlineData("OpenAI")]
    [InlineData("Ollama")]
    public async Task AUDIT_008_ActualHostAuthenticationDenialsAreSafeAndSendNothing(string provider)
    {
        using var guard = new ExternalProviderRequestGuard();
        using var terminal = Terminal();
        await using var factory = Factory(provider, guard, terminal);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

        using var missing = await client.PostAsJsonAsync("/test/approvals", Target(Guid.NewGuid()), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);

        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Bearer " + new string('B', 64));
        using var invalid = await client.PostAsJsonAsync("/test/approvals", Target(Guid.NewGuid()), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);

        var entries = factory.Services.GetRequiredService<IToolAuditJournal>().GetEntries();
        Assert.Equal(2, entries.Count);
        Assert.All(entries, entry =>
        {
            Assert.Equal("LocalOperatorAuthentication", entry.ToolName);
            Assert.Equal(ToolAuditOutcome.Denied, entry.Outcome);
            Assert.Equal("AuthenticationRequired", entry.Reason);
            Assert.Null(entry.Approval);
            Assert.Null(entry.OrganizationId);
            Assert.Null(entry.EmployeeId);
            Assert.Null(entry.AgentKey);
            Assert.Null(entry.ExecutionId);
            Assert.Null(entry.AssignmentId);
            Assert.DoesNotContain(entry.Reason, "B");
        });
        Assert.DoesNotContain(entries, entry => entry.ToolName == "HumanApproval");
        Assert.Equal(0, guard.RequestCount);
        Assert.Equal(0, terminal.SendCount);
    }

    [Theory]
    [InlineData("OpenAI")]
    [InlineData("Ollama")]
    public async Task AUDIT_013_ActualHostJournalAndReportCompositionIsShared(string provider)
    {
        using var guard = new ExternalProviderRequestGuard();
        using var terminal = Terminal();
        await using var factory = Factory(provider, guard, terminal, approved: true);
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);
        var services = factory.Services;
        var journal = services.GetRequiredService<IToolAuditJournal>();
        Assert.IsType<InMemoryToolAuditJournal>(journal);
        Assert.Same(journal, services.GetRequiredService<IToolAuditJournal>());
        var reportReader = services.GetRequiredService<SecurityAuditReportReader>();

        var target = Seed(services);
        using var create = await client.PostAsJsonAsync("/test/approvals", target, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var approval = await create.Content.ReadFromJsonAsync<HumanApproval>(TestContext.Current.CancellationToken);
        Assert.NotNull(approval);

        using var mismatch = await client.PostAsJsonAsync("/test/approvals/" + approval.ApprovalId + "/approve",
            target with { CandidateRevision = new string('d', 40) }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, mismatch.StatusCode);

        var unbound = reportReader.GetUnbound();
        Assert.Empty(unbound.SecurityEvents);
        Assert.Equal(journal.GetEntries().Count, (int)unbound.JournalEntryCount);

        var executionReport = reportReader.Get(target.ExecutionId);
        Assert.NotNull(executionReport);
        Assert.NotEmpty(executionReport.SecurityEvents);
        Assert.NotEmpty(executionReport.ExecutionAudit!.Events);
        Assert.Equal(target.ExecutionId, executionReport.ExecutionAudit.ExecutionId);
        Assert.DoesNotContain(executionReport.SecurityEvents, item => item.Entry.ExecutionId != target.ExecutionId);

        Assert.DoesNotContain(services.GetServices<AIFunction>(), function => function.Name.Contains("approval", StringComparison.OrdinalIgnoreCase));
        Assert.Null(services.GetService<HumanApprovalAuthority>());
        Assert.Equal(0, guard.RequestCount);
        Assert.Equal(0, terminal.SendCount);
    }

    private static HumanApprovalTarget Target(Guid executionId) => new(
        HumanApprovalTarget.ReleaseHandoffAction,
        Scope.OrganizationId,
        executionId,
        Scope.RepositoryId,
        Scope.RepositoryRevision,
        new string('b', 40),
        new string('c', 64));

    private static HumanApprovalTarget Seed(IServiceProvider services)
    {
        var directory = services.GetRequiredService<EmployeeDirectory>();
        var store = services.GetRequiredService<IExecutionLifecycleStore>();
        var executionId = Guid.NewGuid();
        store.Start(executionId, AdvisoryExecutionPurpose.Delegation,
            new WorkItemSeed(Scope.OrganizationId, "Synthetic") { ResourceScope = Scope },
            new AdvisoryExecutionOrigin(LocalOperatorAuthenticationHandler.OperatorSubject, AdvisoryExecutionPurpose.Delegation));
        var assignments = new[] { "SoftwareEngineer", "QAEngineer" }.Select((role, index) =>
            new WorkAssignment(Guid.NewGuid(), index + 1, directory.RequireActive("CTO").Id,
                directory.RequireActive(role).Id, role, "Synthetic", "Synthetic", ["criterion"], [], WorkAssignmentStatus.Planned)).ToArray();
        store.RecordPlan(executionId, assignments);
        foreach (var assignment in assignments)
        {
            store.StartAssignment(executionId, assignment.AssignmentId);
            store.FinishAssignment(executionId, assignment.AssignmentId, WorkAssignmentStatus.Completed);
        }
        store.Transition(executionId, ExecutionLifecycleStatus.Completed, ExecutionLifecycleReason.AdvisoryCompleted);
        return Target(executionId);
    }

    private static SyntheticOllamaTerminalHandler Terminal() => new((_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));

    private static WebApplicationFactory<Program> Factory(string provider, ExternalProviderRequestGuard guard,
        SyntheticOllamaTerminalHandler terminal, bool approved = false)
    {
        WebApplicationFactory<Program> factory;
        if (provider == "Ollama") factory = OllamaTestHost.Create("Development", OllamaTestHost.LocalSettings(), terminal);
        else
        {
            var settings = SyntheticIntegrationTestHost.CreateSettings();
            settings["Inference:Provider"] = "OpenAI";
            factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                SyntheticIntegrationTestHost.Configure(builder, "Development", settings, guard));
        }
        if (!approved) return factory;
        return factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ApprovedPilotResources>();
            services.AddSingleton(new ApprovedPilotResources(Scope));
        }));
    }
}
