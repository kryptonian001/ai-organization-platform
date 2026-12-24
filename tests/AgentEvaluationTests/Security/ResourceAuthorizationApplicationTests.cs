using System.Collections.Immutable;
using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Agents.WebAPI.Security;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Runtime;
using Organization.Application.Security;
using Organization.Application.Services.Security;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.Resources;
using Organization.Domain.WorkItems;

namespace AgentEvaluationTests.Security;

public sealed class ResourceAuthorizationApplicationTests
{
    private const string Organization = "synthetic-organization";
    private const string Revision = "0123456789abcdef0123456789abcdef01234567";

    private static readonly Guid ExecutionId =
        Guid.Parse("b39c1b3f-3e81-4cb8-9c2c-2f4d8aa10a14");

    private static readonly Guid AssignmentId =
        Guid.Parse("d3b1dc68-bf6c-4df3-a4a5-012ac9c66b21");

    public static TheoryData<string, string> ProviderRoleCases => new()
    {
        { "OpenAI", "CTO" },
        { "OpenAI", "SRE" },
        { "OpenAI", "SoftwareEngineer" },
        { "OpenAI", "QAEngineer" },
        { "Ollama", "CTO" },
        { "Ollama", "SRE" },
        { "Ollama", "SoftwareEngineer" },
        { "Ollama", "QAEngineer" }
    };

    [Theory]
    [MemberData(nameof(ProviderRoleCases))]
    public async Task RESOURCE_014_ActualProgramDeniesResourceReadWithoutApprovedScope(
        string provider,
        string role)
    {
        using var guard = new ExternalProviderRequestGuard();
        using var ollamaTerminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        await using var factory = CreateProviderFactory(provider, guard, ollamaTerminal);
        var services = factory.Services;
        var scope = new PilotResourceScope(
            Organization, "site-pilot", "repo-pilot", Revision,
            "engineering-workspace", "qa-workspace");

        Assert.Null(services.GetRequiredService<ApprovedPilotResources>().Scope);
        Assert.Null(services.GetService<IResourceReadTerminal>());
        Assert.IsType<ResourceAuthorization>(services.GetRequiredService<ResourceAuthorization>());
        var gateway = services.GetRequiredKeyedService<ResourceReadGateway>(role);
        Assert.Same(gateway, services.GetRequiredKeyedService<ResourceReadGateway>(role));

        var directory = services.GetRequiredService<EmployeeDirectory>();
        var employee = directory.RequireActive(role);
        var assignedBy = directory.RequireActive(role == "CTO" ? "SRE" : "CTO").Id;
        var store = services.GetRequiredService<IExecutionLifecycleStore>();
        var origin = new AdvisoryExecutionOrigin(
            LocalOperatorAuthenticationHandler.OperatorSubject,
            AdvisoryExecutionPurpose.Delegation);

        store.Start(ExecutionId, AdvisoryExecutionPurpose.Delegation,
            new WorkItemSeed(Organization, "Synthetic resource read") { ResourceScope = scope },
            origin);
        store.RecordPlan(ExecutionId,
        [
            new WorkAssignment(AssignmentId, 1, assignedBy, employee.Id, employee.AgentKey,
                "Synthetic assignment", "Read synthetic resource",
                ImmutableArray.Create("Record a finding"), ImmutableArray<string>.Empty,
                WorkAssignmentStatus.Planned)
        ]);
        store.StartAssignment(ExecutionId, AssignmentId);

        var work = Assert.IsType<WorkItemSnapshot>(store.GetWorkItem(ExecutionId));
        Assert.Equal(ExecutionLifecycleStatus.Running, work.Execution.State.Status);
        Assert.Equal(AdvisoryExecutionPurpose.Delegation, work.Execution.Purpose);
        Assert.Equal(LocalOperatorAuthenticationHandler.OperatorSubject, work.Execution.InitiatingPrincipal);
        Assert.Equal(scope, work.Work.ResourceScope);
        var assignment = Assert.Single(work.Work.Assignments);
        Assert.Equal(WorkAssignmentStatus.Running, assignment.Status);
        Assert.Equal(AssignmentId, assignment.AssignmentId);
        Assert.Equal(employee.Id, assignment.EmployeeId);
        Assert.Equal(role, assignment.AgentKey);

        var usage = services.GetRequiredService<UsageExecutionContext>();
        using var advisoryScope = usage.BeginAdvisoryScope(ExecutionId, origin);
        using var assignmentScope = usage.BeginScope(ExecutionId, AssignmentId);
        var snapshot = services.GetRequiredKeyedService<IEmployeeExecutionContext>(role).Capture();
        Assert.Equal(Organization, snapshot.OrganizationId);
        Assert.Equal(employee.Id, snapshot.EmployeeId);
        Assert.Equal(role, snapshot.RegisteredAgentKey);
        Assert.Equal(ExecutionId, snapshot.ExecutionId);
        Assert.Equal(AssignmentId, snapshot.AssignmentId);
        Assert.Equal(origin.InitiatingPrincipal, snapshot.InitiatingPrincipal);
        Assert.Equal(origin.Purpose, snapshot.Purpose);

        var request = role switch
        {
            "CTO" or "SRE" => new ResourceReadRequest(
                ResourceReadOperation.ReadWebsiteDiagnostics, scope.WebsiteId),
            "SoftwareEngineer" => new ResourceReadRequest(
                ResourceReadOperation.ReadWorkspaceRevision, scope.EngineerWorkspaceId, Revision),
            "QAEngineer" => new ResourceReadRequest(
                ResourceReadOperation.ReadWorkspaceRevision, scope.QaWorkspaceId, Revision),
            _ => throw new ArgumentOutOfRangeException(nameof(role))
        };

        var journal = services.GetRequiredService<IToolAuditJournal>();
        Assert.Empty(journal.GetEntries());
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            gateway.ReadAsync(request, TestContext.Current.CancellationToken));

        var entry = Assert.Single(journal.GetEntries());
        Assert.Equal(ToolAuditOutcome.Denied, entry.Outcome);
        Assert.Equal("ResourceAuthorityUnavailable", entry.Reason);
        Assert.Equal(ResourceAuthorization.PolicyVersion, entry.PolicyVersion);
        Assert.Equal(Organization, entry.OrganizationId);
        Assert.Equal(employee.Id, entry.EmployeeId);
        Assert.Equal(role, entry.AgentKey);
        Assert.Equal(ExecutionId, entry.ExecutionId);
        Assert.Equal(AssignmentId, entry.AssignmentId);
        Assert.Equal(request.Operation.ToString(), entry.ToolName);
        Assert.Null(entry.ResourceId);
        Assert.Equal(0, guard.RequestCount);
        Assert.Equal(0, ollamaTerminal.SendCount);
    }

    private static WebApplicationFactory<Program> CreateProviderFactory(
        string provider,
        ExternalProviderRequestGuard guard,
        SyntheticOllamaTerminalHandler ollamaTerminal)
    {
        if (provider == "OpenAI")
        {
            var settings = SyntheticIntegrationTestHost.CreateSettings();
            settings["Inference:Provider"] = "OpenAI";
            return new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder => SyntheticIntegrationTestHost.Configure(
                    builder, "Development", settings, guard));
        }

        if (provider == "Ollama")
        {
            return OllamaTestHost.Create(
                "Development", OllamaTestHost.LocalSettings(), ollamaTerminal);
        }

        throw new ArgumentOutOfRangeException(nameof(provider));
    }
}
