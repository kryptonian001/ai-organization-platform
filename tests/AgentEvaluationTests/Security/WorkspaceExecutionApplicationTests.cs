using AgentEvaluationTests.Infrastructure;
using Agents.WebAPI.Security;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Application.Services.Security;
using Organization.Domain.Employees;

namespace AgentEvaluationTests.Security;

public sealed class WorkspaceExecutionApplicationTests
{
    private static readonly string[] EmployeeKeys =
        ["CTO", "SRE", "SoftwareEngineer", "QAEngineer"];

    [Theory]
    [InlineData("OpenAI")]
    [InlineData("Ollama")]
    public async Task ISOLATION_014_ActualProgramKeepsWorkspaceExecutionGuarded(
        string provider)
    {
        using var providerGuard = new ExternalProviderRequestGuard();
        using var ollamaTerminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        await using var factory = CreateFactory(
            provider,
            providerGuard,
            ollamaTerminal);
        var services = factory.Services;

        Assert.IsType<WorkspaceExecutionAuthorization>(
            services.GetRequiredService<WorkspaceExecutionAuthorization>());
        Assert.IsType<ResourceAuthorization>(
            services.GetRequiredService<ResourceAuthorization>());
        Assert.Null(services.GetService<IWorkspaceCheckTerminal>());
        Assert.Null(services.GetRequiredService<ApprovedPilotResources>().Scope);

        var directory = services.GetRequiredService<EmployeeDirectory>();
        foreach (var key in EmployeeKeys)
        {
            var employee = directory.RequireActive(key);
            var context = services.GetRequiredKeyedService<IEmployeeExecutionContext>(key);
            var snapshot = context.Capture();
            Assert.Equal(directory.OrganizationId, snapshot.OrganizationId);
            Assert.Equal(employee.Id, snapshot.EmployeeId);
            Assert.Equal(employee.AgentKey, snapshot.RegisteredAgentKey);

            var gateway = services.GetRequiredKeyedService<WorkspaceExecutionGateway>(key);
            Assert.Same(
                gateway,
                services.GetRequiredKeyedService<WorkspaceExecutionGateway>(key));
        }

        AssertNoWorkspaceExecutionAgentTool(services);
        AssertNoWorkspaceExecutionRoute(services);
        Assert.Equal(0, providerGuard.RequestCount);
        Assert.Equal(0, ollamaTerminal.SendCount);
    }

    private static void AssertNoWorkspaceExecutionAgentTool(
        IServiceProvider services)
    {
        foreach (var key in EmployeeKeys)
        {
            var agent = Assert.IsType<ChatClientAgent>(
                services.GetRequiredKeyedService<AIAgent>(key));
            var tools = GetChatOptions(agent)?.Tools;
            if (tools is null)
            {
                continue;
            }

            Assert.DoesNotContain(tools, tool =>
            {
                var name = Assert.IsAssignableFrom<AIFunction>(tool).Name;
                return name.Contains("workspace", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("execution", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("build", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("validation", StringComparison.OrdinalIgnoreCase);
            });
        }
    }

    private static void AssertNoWorkspaceExecutionRoute(
        IServiceProvider services)
    {
        var routes = services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .ToArray();

        Assert.Contains(routes, route =>
            route.RoutePattern.RawText == "/test/usage/{executionId:guid}");
        var literals = routes
            .SelectMany(route => route.RoutePattern.PathSegments)
            .SelectMany(segment => segment.Parts)
            .OfType<RoutePatternLiteralPart>();
        Assert.DoesNotContain(literals, part =>
            part.Content.Contains("workspace", StringComparison.OrdinalIgnoreCase) ||
            part.Content.Contains("execution", StringComparison.OrdinalIgnoreCase));
    }

    private static ChatOptions? GetChatOptions(ChatClientAgent agent)
    {
        var property = typeof(ChatClientAgent).GetProperty(
            "ChatOptions",
            System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.Public |
            System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(property);
        var value = property.GetValue(agent);
        Assert.True(value is null or ChatOptions);
        return (ChatOptions?)value;
    }

    private static WebApplicationFactory<Program> CreateFactory(
        string provider,
        ExternalProviderRequestGuard providerGuard,
        SyntheticOllamaTerminalHandler ollamaTerminal)
    {
        if (provider == "Ollama")
        {
            return OllamaTestHost.Create(
                "Development",
                OllamaTestHost.LocalSettings(),
                ollamaTerminal);
        }

        if (provider == "OpenAI")
        {
            var settings = SyntheticIntegrationTestHost.CreateSettings();
            settings["Inference:Provider"] = "OpenAI";
            return new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder => SyntheticIntegrationTestHost.Configure(
                    builder,
                    "Development",
                    settings,
                    providerGuard));
        }

        throw new ArgumentOutOfRangeException(nameof(provider));
    }
}
