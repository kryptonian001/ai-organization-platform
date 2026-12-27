using System.Reflection;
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
using Organization.Domain.WorkItems;

namespace AgentEvaluationTests.Security;

public sealed class EngineeringWorkspaceApplicationTests
{
    private static readonly string[] EmployeeKeys =
        ["CTO", "SRE", "SoftwareEngineer", "QAEngineer"];

    private static readonly string[] EngineeringToolNames =
        ["ReadApprovedEngineeringFile", "ApplyIsolatedRemediation"];

    [Theory]
    [InlineData("OpenAI")]
    [InlineData("Ollama")]
    public async Task DefaultCompositionExposesNoEngineeringToolsOrProviderDispatch(
        string provider)
    {
        using var providerGuard = new ExternalProviderRequestGuard();
        using var ollamaTerminal = CreateOllamaTerminal();
        await using var factory = EngineeringApplicationTestHost.CreateFactory(
            provider, null, null, providerGuard, ollamaTerminal);

        Assert.Null(factory.Services.GetRequiredService<ApprovedPilotResources>().Scope);
        AssertTools(factory.Services, expectedEngineerTools: false);
        AssertNoProviderDispatch(providerGuard, ollamaTerminal);
    }

    [Theory]
    [InlineData("OpenAI", "scope-without-file")]
    [InlineData("Ollama", "scope-without-file")]
    [InlineData("OpenAI", "file-without-scope")]
    [InlineData("Ollama", "file-without-scope")]
    [InlineData("OpenAI", "mismatched-scope-file")]
    [InlineData("Ollama", "mismatched-scope-file")]
    public async Task PartialOrMismatchedApprovalNeverExposesEngineeringTools(
        string provider,
        string variant)
    {
        var approvedScope = variant switch
        {
            "scope-without-file" => EngineeringApplicationTestHost.CreateScope(),
            "mismatched-scope-file" => EngineeringApplicationTestHost.CreateScope(
                repository: "synthetic-other-repository"),
            _ => null
        };
        var fileScope = variant == "mismatched-scope-file"
            ? EngineeringApplicationTestHost.CreateScope()
            : approvedScope ?? EngineeringApplicationTestHost.CreateScope();
        var approvedFile = variant == "scope-without-file"
            ? null
            : EngineeringApplicationTestHost.CreateFile(fileScope);

        using var providerGuard = new ExternalProviderRequestGuard();
        using var ollamaTerminal = CreateOllamaTerminal();
        await using var factory = EngineeringApplicationTestHost.CreateFactory(
            provider, approvedScope, approvedFile, providerGuard, ollamaTerminal);

        Assert.Equal(approvedScope, factory.Services.GetRequiredService<ApprovedPilotResources>().Scope);
        AssertTools(factory.Services, expectedEngineerTools: false);
        AssertNoProviderDispatch(providerGuard, ollamaTerminal);
    }

    [Theory]
    [InlineData("OpenAI")]
    [InlineData("Ollama")]
    public async Task CompleteSyntheticApprovalExposesAndExecutesOnlyEngineerTools(
        string provider)
    {
        using var providerGuard = new ExternalProviderRequestGuard();
        using var ollamaTerminal = CreateOllamaTerminal();
        var scope = EngineeringApplicationTestHost.CreateScope();
        var approvedFile = EngineeringApplicationTestHost.CreateFile(scope);
        await using var factory = EngineeringApplicationTestHost.CreateFactory(
            provider, scope, approvedFile, providerGuard, ollamaTerminal);
        var services = factory.Services;

        Assert.Equal(scope, services.GetRequiredService<ApprovedPilotResources>().Scope);
        AssertTools(services, expectedEngineerTools: true);

        var executionId = Guid.Parse(provider == "OpenAI"
            ? "f1000000-0000-0000-0000-000000000001"
            : "f1000000-0000-0000-0000-000000000002");
        var assignmentId = Guid.Parse(provider == "OpenAI"
            ? "f2000000-0000-0000-0000-000000000001"
            : "f2000000-0000-0000-0000-000000000002");
        var origin = EngineeringApplicationTestHost.StartAssignment(
            services, scope, "SoftwareEngineer", executionId, assignmentId);
        var usage = services.GetRequiredService<UsageExecutionContext>();
        var actualAgent = services.GetRequiredKeyedService<AIAgent>("SoftwareEngineer");
        var tools = EngineeringApplicationTestHost.Functions(actualAgent);
        var read = Assert.Single(tools, function => function.Name == "ReadApprovedEngineeringFile");
        var apply = Assert.Single(tools, function => function.Name == "ApplyIsolatedRemediation");

        using (usage.BeginAdvisoryScope(executionId, origin))
        using (usage.BeginScope(executionId, assignmentId))
        {
            var readResult = Assert.IsType<EngineeringFileView>(await read.InvokeAsync(
                new AIFunctionArguments(), TestContext.Current.CancellationToken));
            Assert.Equal(approvedFile.RelativePath, readResult.RelativePath);
            Assert.Equal(approvedFile.ContentSha256, readResult.ContentSha256);

            var candidate = Assert.IsType<EngineeringCandidate>(await apply.InvokeAsync(
                new AIFunctionArguments(new Dictionary<string, object?>
                {
                    ["expectedBaseSha256"] = readResult.ContentSha256,
                    ["oldText"] = "old",
                    ["newText"] = "new"
                }), TestContext.Current.CancellationToken));
            Assert.Equal(executionId, candidate.Data.ExecutionId);
            Assert.Equal(assignmentId, candidate.Data.AssignmentId);
            Assert.Equal("synthetic-employee-software", candidate.Data.EmployeeId);
            Assert.Equal(scope.RepositoryId, candidate.Data.RepositoryId);
            Assert.Equal(scope.EngineerWorkspaceId, candidate.Data.WorkspaceId);
            Assert.Equal(approvedFile.RelativePath, candidate.Data.RelativePath);

            var assignment = Assert.Single(services.GetRequiredService<IExecutionLifecycleStore>()
                .GetWorkItem(executionId)!.Work.Assignments);
            Assert.Equal(WorkAssignmentStatus.Running, assignment.Status);
            Assert.Equal("synthetic-employee-cto", assignment.AssignedByEmployeeId);
        }

        var auditEntries = services.GetRequiredService<IToolAuditJournal>().GetEntries();
        Assert.Equal(4, auditEntries.Count);
        Assert.All(auditEntries, entry =>
        {
            Assert.Equal(scope.OrganizationId, entry.OrganizationId);
            Assert.Equal("synthetic-employee-software", entry.EmployeeId);
            Assert.Equal("SoftwareEngineer", entry.AgentKey);
            Assert.Equal(executionId, entry.ExecutionId);
            Assert.Equal(assignmentId, entry.AssignmentId);
        });

        var lifecycle = services.GetRequiredService<IExecutionLifecycleStore>();
        lifecycle.FinishAssignment(executionId, assignmentId, WorkAssignmentStatus.Completed);
        lifecycle.Transition(executionId, ExecutionLifecycleStatus.Completed,
            ExecutionLifecycleReason.AdvisoryCompleted);
        AssertNoProviderDispatch(providerGuard, ollamaTerminal);
    }

    private static void AssertTools(IServiceProvider services, bool expectedEngineerTools)
    {
        foreach (var role in EmployeeKeys)
        {
            var tools = EngineeringApplicationTestHost.Functions(
                services.GetRequiredKeyedService<AIAgent>(role));
            var engineeringNames = tools.Select(tool => tool.Name)
                .Where(name => EngineeringToolNames.Contains(name, StringComparer.Ordinal))
                .ToArray();
            if (role == "SoftwareEngineer" && expectedEngineerTools)
            {
                Assert.Equal(EngineeringToolNames, engineeringNames);
            }
            else
            {
                Assert.Empty(engineeringNames);
            }
        }
    }

    private static void AssertNoProviderDispatch(
        ExternalProviderRequestGuard providerGuard,
        SyntheticOllamaTerminalHandler ollamaTerminal)
    {
        Assert.Equal(0, providerGuard.RequestCount);
        Assert.Equal(0, ollamaTerminal.SendCount);
    }

    private static SyntheticOllamaTerminalHandler CreateOllamaTerminal() =>
        new((_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
}

internal static class EngineeringApplicationTestHost
{
    internal const string Source = "class SyntheticSource { const string Marker = \"old\"; }\n";
    private const string Revision = "0123456789abcdef0123456789abcdef01234567";

    internal static PilotResourceScope CreateScope(
        string repository = "synthetic-repository") => new(
        "synthetic-organization",
        "synthetic-site",
        repository,
        Revision,
        "synthetic-engineering-workspace",
        "synthetic-qa-workspace");

    internal static ApprovedEngineeringFile CreateFile(PilotResourceScope scope) => new(
        scope,
        "src/SyntheticSource.cs",
        Source,
        EngineeringCandidatePolicy.HashText(Source));

    internal static WebApplicationFactory<Program> CreateFactory(
        string provider,
        PilotResourceScope? approvedScope,
        ApprovedEngineeringFile? approvedFile,
        ExternalProviderRequestGuard providerGuard,
        SyntheticOllamaTerminalHandler ollamaTerminal)
    {
        if (provider == "Ollama")
        {
            var factory = OllamaTestHost.Create(
                "Development",
                OllamaTestHost.LocalSettings(),
                ollamaTerminal);
            return factory.WithWebHostBuilder(builder =>
                builder.ConfigureTestServices(services =>
                    ConfigureApprovedSources(services, approvedScope, approvedFile)));
        }

        if (provider != "OpenAI")
        {
            throw new ArgumentOutOfRangeException(nameof(provider));
        }

        var settings = SyntheticIntegrationTestHost.CreateSettings();
        settings["Inference:Provider"] = "OpenAI";
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            SyntheticIntegrationTestHost.Configure(
                builder,
                "Development",
                settings,
                providerGuard);
            builder.ConfigureTestServices(services =>
                ConfigureApprovedSources(services, approvedScope, approvedFile));
        });
    }

    internal static void ConfigureApprovedSources(
        IServiceCollection services,
        PilotResourceScope? approvedScope,
        ApprovedEngineeringFile? approvedFile)
    {
        services.RemoveAll<ApprovedPilotResources>();
        services.AddSingleton(new ApprovedPilotResources(approvedScope));
        services.RemoveAll<ApprovedEngineeringFile>();
        if (approvedFile is not null)
        {
            services.AddSingleton(approvedFile);
        }
    }

    internal static AIFunction[] Functions(AIAgent agent)
    {
        var chatAgent = Assert.IsType<ChatClientAgent>(agent);
        var property = typeof(ChatClientAgent).GetProperty(
            "ChatOptions",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.NotNull(property);
        var value = property.GetValue(chatAgent);
        Assert.True(value is null or ChatOptions);
        var tools = (value as ChatOptions)?.Tools;
        return tools is null
            ? []
            : tools.Select(tool => Assert.IsAssignableFrom<AIFunction>(tool)).ToArray();
    }

    internal static AdvisoryExecutionOrigin StartAssignment(
        IServiceProvider services,
        PilotResourceScope scope,
        string role,
        Guid executionId,
        Guid assignmentId)
    {
        var directory = services.GetRequiredService<EmployeeDirectory>();
        var employee = directory.RequireActive(role);
        var assignerRole = role == "CTO" ? "SRE" : "CTO";
        var origin = new AdvisoryExecutionOrigin(
            LocalOperatorAuthenticationHandler.OperatorSubject,
            AdvisoryExecutionPurpose.Delegation);
        var lifecycle = services.GetRequiredService<IExecutionLifecycleStore>();
        lifecycle.Start(
            executionId,
            AdvisoryExecutionPurpose.Delegation,
            new WorkItemSeed(scope.OrganizationId, "Synthetic engineering assignment")
            {
                ResourceScope = scope
            },
            origin);
        lifecycle.RecordPlan(
            executionId,
            [new WorkAssignment(
                assignmentId,
                1,
                directory.RequireActive(assignerRole).Id,
                employee.Id,
                role,
                "Synthetic engineering task",
                "Inspect the independently approved synthetic source",
                ["Retain candidate evidence"],
                [],
                WorkAssignmentStatus.Planned)]);
        lifecycle.StartAssignment(executionId, assignmentId);
        return origin;
    }
}
