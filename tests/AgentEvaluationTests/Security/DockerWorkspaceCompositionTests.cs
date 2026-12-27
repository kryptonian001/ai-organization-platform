using AgentEvaluationTests.Infrastructure;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Organization.Application.Interfaces.Security;
using Organization.Application.Services.Security;
using Organization.Infrastructure.Security;

namespace AgentEvaluationTests.Security;

public sealed class DockerWorkspaceCompositionTests
{
    [Theory]
    [InlineData("OpenAI")]
    [InlineData("Ollama")]
    public async Task ProductionCompositionDoesNotActivateDockerWorkspaceExecution(
        string provider)
    {
        using var providerGuard = new ExternalProviderRequestGuard();
        using var ollamaTerminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        await using var factory = CreateFactory(provider, providerGuard, ollamaTerminal);
        var services = factory.Services;

        Assert.Null(services.GetService<IWorkspaceCheckTerminal>());
        Assert.Null(services.GetService<DockerWorkspaceTerminal>());
        Assert.Null(services.GetService<DockerCliRunner>());
        Assert.Null(services.GetService<IDockerCliRunner>());

        foreach (var gateway in new[]
                 {
                     services.GetRequiredKeyedService<WorkspaceExecutionGateway>("CTO"),
                     services.GetRequiredKeyedService<WorkspaceExecutionGateway>("SRE"),
                     services.GetRequiredKeyedService<WorkspaceExecutionGateway>("SoftwareEngineer"),
                     services.GetRequiredKeyedService<WorkspaceExecutionGateway>("QAEngineer")
                 })
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                gateway.ExecuteAsync(
                    new Organization.Application.Security.WorkspaceCheckRequest(
                        Organization.Application.Security.WorkspaceCheckOperation.BuildImplementation,
                        "synthetic-workspace",
                        "0123456789abcdef0123456789abcdef01234567"),
                    TestContext.Current.CancellationToken));
        }

        foreach (var key in new[] { "CTO", "SRE", "SoftwareEngineer", "QAEngineer" })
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
                return name.Contains("docker", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("workspace", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("execution", StringComparison.OrdinalIgnoreCase);
            });
        }

        Assert.Equal(0, providerGuard.RequestCount);
        Assert.Equal(0, ollamaTerminal.SendCount);
    }

    [Fact]
    public void DockerInfrastructureTypesAreNotRegisteredAsServiceTypes()
    {
        var registrations = new List<Microsoft.Extensions.DependencyInjection.ServiceDescriptor>();
        using var factory = OllamaTestHost.CreateForRegistrationInspection(
            "Development",
            OllamaTestHost.LocalSettings(),
            registrations);

        _ = factory.Services;

        Assert.DoesNotContain(registrations,
            descriptor => descriptor.ServiceType == typeof(DockerWorkspaceTerminal));
        Assert.DoesNotContain(registrations,
            descriptor => descriptor.ServiceType == typeof(DockerCliRunner));
        Assert.DoesNotContain(registrations,
            descriptor => descriptor.ServiceType == typeof(IDockerCliRunner));
        Assert.DoesNotContain(registrations,
            descriptor => descriptor.ImplementationType == typeof(DockerWorkspaceTerminal));
        Assert.DoesNotContain(registrations,
            descriptor => descriptor.ImplementationType == typeof(DockerCliRunner));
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
