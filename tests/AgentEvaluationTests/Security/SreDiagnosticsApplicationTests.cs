using System.Reflection;
using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Agents.WebAPI.Security;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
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
using Organization.Domain.Incidents;
using Organization.Domain.Resources;
using Organization.Domain.WorkItems;

namespace AgentEvaluationTests.Security;

public sealed class SreDiagnosticsApplicationTests
{
    private const string OrganizationId = "synthetic-organization";
    private const string WebsiteId = "synthetic-website";
    private const string Revision = "0123456789abcdef0123456789abcdef01234567";
    private static readonly DateTimeOffset ObservedAt =
        new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] EmployeeKeys =
        ["CTO", "SRE", "SoftwareEngineer", "QAEngineer"];

    [Theory]
    [InlineData("OpenAI")]
    [InlineData("Ollama")]
    public async Task DefaultCompositionHasNoDiagnosticAuthorityToolOrProviderDispatch(string provider)
    {
        using var providerGuard = new ExternalProviderRequestGuard();
        using var ollama = CreateOllamaHandler();
        await using var factory = CreateFactory(provider, providerGuard, ollama);
        var services = factory.Services;

        Assert.Null(services.GetRequiredService<ApprovedPilotResources>().Scope);
        Assert.Null(services.GetService<IWebsiteDiagnosticEvidenceReader>());
        Assert.Null(services.GetService<IResourceReadTerminal>());
        Assert.DoesNotContain(
            ToolNames(services.GetRequiredKeyedService<AIAgent>("SRE")),
            name => name == "ReadWebsiteDiagnostics");
        AssertNoOtherRoleHasDiagnosticTool(services);
        Assert.Equal(0, providerGuard.RequestCount);
        Assert.Equal(0, ollama.SendCount);
    }

    [Theory]
    [InlineData("OpenAI")]
    [InlineData("Ollama")]
    public async Task ConditionalCompositionExposesAndExecutesOnlySreDiagnosticCapability(string provider)
    {
        using var providerGuard = new ExternalProviderRequestGuard();
        using var ollama = CreateOllamaHandler();
        var scope = CreateScope();
        var reader = new SyntheticEvidenceReader(CreateObservation());
        await using var factory = CreateFactory(
            provider,
            providerGuard,
            ollama,
            services =>
            {
                services.RemoveAll<ApprovedPilotResources>();
                services.AddSingleton(new ApprovedPilotResources(scope));
                services.AddSingleton<IWebsiteDiagnosticEvidenceReader>(reader);
            });
        var services = factory.Services;

        Assert.Equal(scope, services.GetRequiredService<ApprovedPilotResources>().Scope);
        Assert.Same(reader, services.GetRequiredService<IWebsiteDiagnosticEvidenceReader>());
        var sreAgent = services.GetRequiredKeyedService<AIAgent>("SRE");
        Assert.Contains("ReadWebsiteDiagnostics", ToolNames(sreAgent));
        var diagnosticFunction = Assert.Single(
            Functions(sreAgent),
            function => function.Name == "ReadWebsiteDiagnostics");
        var sreGateway = services.GetRequiredKeyedService<ResourceReadGateway>("SRE");
        Assert.Same(sreGateway, services.GetRequiredKeyedService<ResourceReadGateway>("SRE"));
        AssertNoOtherRoleHasDiagnosticTool(services);
        foreach (var role in new[] { "CTO", "SoftwareEngineer", "QAEngineer" })
        {
            var employee = services.GetRequiredService<EmployeeDirectory>().RequireActive(role);
            Assert.False(EmployeeCapabilityPolicy.IsEligible(
                services.GetRequiredService<EmployeeDirectory>(),
                OrganizationId,
                employee.Id,
                role,
                EmployeeCapability.ReadWebsiteDiagnostics));
        }

        var lifecycle = services.GetRequiredService<IExecutionLifecycleStore>();
        var directory = services.GetRequiredService<EmployeeDirectory>();
        var usage = services.GetRequiredService<UsageExecutionContext>();
        var executionId = Guid.Parse("dfbd3086-1523-4ee0-9e3e-f8e87bf203f4");
        var assignmentId = Guid.Parse("b4c9f96d-ed50-40bd-904d-b9a6a53a1a36");
        var origin = new AdvisoryExecutionOrigin(
            LocalOperatorAuthenticationHandler.OperatorSubject,
            AdvisoryExecutionPurpose.Delegation);
        StartAssignment(lifecycle, scope, directory, "SRE", executionId, assignmentId, origin);
        using (usage.BeginAdvisoryScope(executionId, origin))
        using (usage.BeginScope(executionId, assignmentId))
        {
            var result = await diagnosticFunction.InvokeAsync(
                new AIFunctionArguments(),
                TestContext.Current.CancellationToken);
            using var document = System.Text.Json.JsonDocument.Parse(Assert.IsType<string>(result));
            Assert.Equal(
                CreateObservation().IncidentId,
                document.RootElement.GetProperty("IncidentId").GetGuid());
            Assert.Equal(
                CreateObservation().ObservationId,
                document.RootElement.GetProperty("ObservationId").GetGuid());
            Assert.Equal(1, reader.Calls);
            Assert.Equal(OrganizationId, reader.LastOrganizationId);
            Assert.Equal(WebsiteId, reader.LastWebsiteId);
        }
        FinishAssignment(lifecycle, executionId, assignmentId);

        foreach (var role in new[] { "CTO", "SoftwareEngineer", "QAEngineer" })
        {
            var deniedExecution = Guid.Parse(role switch
            {
                "CTO" => "09cb7ccd-f35f-476e-9640-4ea97c6c08ac",
                "SoftwareEngineer" => "254dd9de-ae61-4d87-a616-488939fc5aa4",
                _ => "65e5c4db-f672-4dc7-b995-3723188f4109"
            });
            var deniedAssignment = Guid.Parse(role switch
            {
                "CTO" => "238fb8ba-1470-476e-a6ee-a76d8bbf4e74",
                "SoftwareEngineer" => "de4dce41-79ec-462f-8bf5-0c7220d0aacc",
                _ => "d72950ed-a435-41e5-bc41-22c4db245f12"
            });
            StartAssignment(lifecycle, scope, directory, role, deniedExecution, deniedAssignment, origin);
            using (usage.BeginAdvisoryScope(deniedExecution, origin))
            using (usage.BeginScope(deniedExecution, deniedAssignment))
            {
                var gateway = services.GetRequiredKeyedService<ResourceReadGateway>(role);
                await Assert.ThrowsAsync<InvalidOperationException>(() => gateway.ReadAsync(
                    new ResourceReadRequest(ResourceReadOperation.ReadWebsiteDiagnostics, WebsiteId),
                    TestContext.Current.CancellationToken));
            }
            FinishAssignment(lifecycle, deniedExecution, deniedAssignment);
            Assert.Equal(1, reader.Calls);
        }

        Assert.Equal(0, providerGuard.RequestCount);
        Assert.Equal(0, ollama.SendCount);
    }

    [Theory]
    [InlineData("OpenAI", "scope-without-reader")]
    [InlineData("OpenAI", "reader-without-scope")]
    [InlineData("Ollama", "scope-without-reader")]
    [InlineData("Ollama", "reader-without-scope")]
    public async Task PartialDiagnosticConfigurationNeverExposesTheTool(
        string provider,
        string variant)
    {
        using var providerGuard = new ExternalProviderRequestGuard();
        using var ollama = CreateOllamaHandler();
        var scope = variant == "scope-without-reader" ? CreateScope() : null;
        var reader = variant == "reader-without-scope"
            ? new SyntheticEvidenceReader(CreateObservation())
            : null;
        await using var factory = CreateFactory(
            provider,
            providerGuard,
            ollama,
            services =>
            {
                services.RemoveAll<ApprovedPilotResources>();
                services.AddSingleton(new ApprovedPilotResources(scope));
                if (reader is not null)
                {
                    services.AddSingleton<IWebsiteDiagnosticEvidenceReader>(reader);
                }
            });
        var services = factory.Services;

        Assert.Equal(scope, services.GetRequiredService<ApprovedPilotResources>().Scope);
        Assert.Equal(reader is not null, services.GetService<IWebsiteDiagnosticEvidenceReader>() is not null);
        Assert.DoesNotContain(
            ToolNames(services.GetRequiredKeyedService<AIAgent>("SRE")),
            name => name == "ReadWebsiteDiagnostics");
        AssertNoOtherRoleHasDiagnosticTool(services);
        Assert.Equal(0, providerGuard.RequestCount);
        Assert.Equal(0, ollama.SendCount);
    }

    private static WebApplicationFactory<Program> CreateFactory(
        string provider,
        ExternalProviderRequestGuard providerGuard,
        SyntheticOllamaTerminalHandler ollama,
        Action<IServiceCollection>? configureServices = null)
    {
        if (provider == "Ollama")
        {
            var factory = OllamaTestHost.Create(
                "Development",
                OllamaTestHost.LocalSettings(),
                ollama);
            return configureServices is null
                ? factory
                : factory.WithWebHostBuilder(builder =>
                    builder.ConfigureTestServices(configureServices));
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
            if (configureServices is not null)
            {
                builder.ConfigureTestServices(configureServices);
            }
        });
    }

    private static SyntheticOllamaTerminalHandler CreateOllamaHandler() =>
        new((_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));

    private static PilotResourceScope CreateScope() => new(
        OrganizationId,
        WebsiteId,
        "synthetic-repository",
        Revision,
        "synthetic-engineering-workspace",
        "synthetic-qa-workspace");

    private static IncidentObservation CreateObservation() => new(
        Guid.Parse("86cd2606-4d31-4753-9bc5-bbb50379f661"),
        Guid.Parse("5c2e9e15-a2ce-4eb6-84d0-77f80c3c0d0e"),
        OrganizationId,
        WebsiteId,
        ObservedAt,
        WebsiteObservationOutcome.Inconclusive);

    private static void StartAssignment(
        IExecutionLifecycleStore lifecycle,
        PilotResourceScope scope,
        EmployeeDirectory directory,
        string role,
        Guid executionId,
        Guid assignmentId,
        AdvisoryExecutionOrigin origin)
    {
        var employee = directory.RequireActive(role);
        var assignedBy = directory.RequireActive(
            role == "CTO" ? "SRE" : "CTO").Id;
        lifecycle.Start(
            executionId,
            AdvisoryExecutionPurpose.Delegation,
            new WorkItemSeed(OrganizationId, "Read approved website evidence")
            {
                ResourceScope = scope
            },
            origin);
        lifecycle.RecordPlan(
            executionId,
            [new WorkAssignment(
                assignmentId,
                1,
                assignedBy,
                employee.Id,
                role,
                "Synthetic diagnostic read",
                "Read the approved diagnostic evidence",
                ["Preserve the observation identity"],
                [],
                WorkAssignmentStatus.Planned)]);
        lifecycle.StartAssignment(executionId, assignmentId);
    }

    private static void FinishAssignment(
        IExecutionLifecycleStore lifecycle,
        Guid executionId,
        Guid assignmentId)
    {
        lifecycle.FinishAssignment(
            executionId,
            assignmentId,
            WorkAssignmentStatus.Completed);
        lifecycle.Transition(
            executionId,
            ExecutionLifecycleStatus.Completed,
            ExecutionLifecycleReason.AdvisoryCompleted);
    }

    private static void AssertNoOtherRoleHasDiagnosticTool(IServiceProvider services)
    {
        foreach (var role in EmployeeKeys.Where(role => role != "SRE"))
        {
            Assert.DoesNotContain(
                ToolNames(services.GetRequiredKeyedService<AIAgent>(role)),
                name => name == "ReadWebsiteDiagnostics");
        }
    }

    private static string[] ToolNames(AIAgent agent) =>
        Functions(agent).Select(function => function.Name).ToArray();

    private static AIFunction[] Functions(AIAgent agent)
    {
        Assert.IsType<ChatClientAgent>(agent);
        var property = typeof(ChatClientAgent).GetProperty(
            "ChatOptions",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.NotNull(property);
        var value = property.GetValue(agent);
        Assert.True(value is null or ChatOptions);
        var tools = (value as ChatOptions)?.Tools;
        return tools is null
            ? []
            : tools.Select(tool => Assert.IsAssignableFrom<AIFunction>(tool)).ToArray();
    }

    private sealed class SyntheticEvidenceReader(IncidentObservation observation)
        : IWebsiteDiagnosticEvidenceReader
    {
        internal int Calls { get; private set; }
        internal string? LastOrganizationId { get; private set; }
        internal string? LastWebsiteId { get; private set; }

        public Task<IncidentObservation?> ReadLatestAsync(
            string organizationId,
            string websiteId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            LastOrganizationId = organizationId;
            LastWebsiteId = websiteId;
            return Task.FromResult<IncidentObservation?>(observation);
        }
    }

    }
