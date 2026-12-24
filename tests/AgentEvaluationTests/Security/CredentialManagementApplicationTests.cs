using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Agents.WebAPI.Security;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Runtime;
using Organization.Application.Security;
using Organization.Application.Services.Security;
using Organization.Contracts.Runtime;
using Organization.Domain.Executions;
using Organization.Domain.Resources;
using Organization.Domain.WorkItems;

namespace AgentEvaluationTests.Security;

public sealed class CredentialManagementApplicationTests
{
    [Theory]
    [InlineData("OpenAI", "CTO")]
    [InlineData("OpenAI", "SRE")]
    [InlineData("OpenAI", "SoftwareEngineer")]
    [InlineData("OpenAI", "QAEngineer")]
    [InlineData("Ollama", "CTO")]
    [InlineData("Ollama", "SRE")]
    [InlineData("Ollama", "SoftwareEngineer")]
    [InlineData("Ollama", "QAEngineer")]
    public async Task ActualProgramHasNoCredentialedCompositionAndGatewayDenies(string provider, string role)
    {
        using var guard = new ExternalProviderRequestGuard();
        using var ollama = new SyntheticOllamaTerminalHandler((_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        await using var factory = CreateFactory(provider, guard, ollama);
        var services = factory.Services;
        Assert.Null(services.GetService<IRepositoryReadCredentialSource>());
        Assert.Null(services.GetService<EnvironmentRepositoryReadCredentialSource>());
        Assert.Null(services.GetService<IRepositoryRevisionProbe>());
        Assert.Null(services.GetService<ScopedRepositoryReadTerminal>());
        Assert.Null(services.GetService<IResourceReadTerminal>());
        Assert.Null(services.GetRequiredService<ApprovedPilotResources>().Scope);
        Assert.DoesNotContain(services.GetServices<AIFunction>(), function =>
            function.Name.Contains("repository", StringComparison.OrdinalIgnoreCase));
        foreach (var key in new[] { "CTO", "SRE", "SoftwareEngineer", "QAEngineer" })
        {
            Assert.Null(services.GetKeyedService<IRepositoryReadCredentialSource>(key));
            Assert.Null(services.GetKeyedService<IRepositoryRevisionProbe>(key));
            Assert.Null(services.GetKeyedService<IResourceReadTerminal>(key));
            var agent = Assert.IsType<ChatClientAgent>(services.GetRequiredKeyedService<AIAgent>(key));
            var property = typeof(ChatClientAgent).GetProperty("ChatOptions",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(property);
            var value = property.GetValue(agent);
            Assert.True(value is null or ChatOptions);
            var tools = (value as ChatOptions)?.Tools;
            if (key == "CTO")
            {
                Assert.NotNull(tools);
                var toolNames = tools.Select(tool => Assert.IsAssignableFrom<AIFunction>(tool).Name).OrderBy(name => name);
                Assert.Equal(new[] { "GetEmployeeInformation", "GetOrganizationInformation" }, toolNames);
            }
            else if (tools is not null)
                Assert.Empty(tools);
        }

        var scope = new PilotResourceScope("synthetic-organization", "site", "repo",
            ResourceTestFixture.Revision, "engineering", "qa");
        var employee = services.GetRequiredService<Organization.Domain.Employees.EmployeeDirectory>().RequireActive(role);
        var store = services.GetRequiredService<IExecutionLifecycleStore>();
        var executionId = Guid.NewGuid();
        var assignmentId = Guid.NewGuid();
        var origin = new AdvisoryExecutionOrigin(LocalOperatorAuthenticationHandler.OperatorSubject, AdvisoryExecutionPurpose.Delegation);
        store.Start(executionId, AdvisoryExecutionPurpose.Delegation,
            new WorkItemSeed(scope.OrganizationId, "synthetic read") { ResourceScope = scope }, origin);
        store.RecordPlan(executionId, [new WorkAssignment(assignmentId, 1, "synthetic-assigner", employee.Id,
            employee.AgentKey, "synthetic", "synthetic", ["synthetic"], [], WorkAssignmentStatus.Planned)]);
        store.StartAssignment(executionId, assignmentId);
        var usage = services.GetRequiredService<UsageExecutionContext>();
        using var advisory = usage.BeginAdvisoryScope(executionId, origin);
        using var assignment = usage.BeginScope(executionId, assignmentId);
        var request = new ResourceReadRequest(ResourceReadOperation.ReadRepositoryRevision, scope.RepositoryId, scope.RepositoryRevision);
        var gateway = services.GetRequiredKeyedService<ResourceReadGateway>(role);
        var journal = services.GetRequiredService<IToolAuditJournal>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => gateway.ReadAsync(request, TestContext.Current.CancellationToken));
        var entry = Assert.Single(journal.GetEntries());
        Assert.Equal(ToolAuditOutcome.Denied, entry.Outcome);
        Assert.Equal("ResourceAuthorityUnavailable", entry.Reason);
        Assert.Null(entry.ResourceId);
        Assert.Equal(executionId, entry.ExecutionId);
        Assert.Equal(assignmentId, entry.AssignmentId);
        Assert.Equal(0, guard.RequestCount);
        Assert.Equal(0, ollama.SendCount);
    }

    private static WebApplicationFactory<Program> CreateFactory(string provider,
        ExternalProviderRequestGuard guard, SyntheticOllamaTerminalHandler ollama)
    {
        if (provider == "Ollama") return OllamaTestHost.Create("Development", OllamaTestHost.LocalSettings(), ollama);
        var settings = SyntheticIntegrationTestHost.CreateSettings();
        settings["Inference:Provider"] = "OpenAI";
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            SyntheticIntegrationTestHost.Configure(builder, "Development", settings, guard));
    }
}
