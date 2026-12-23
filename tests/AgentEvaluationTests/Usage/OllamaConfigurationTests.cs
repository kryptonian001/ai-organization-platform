using System.Net;
using System.Net.Http.Json;
using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Middleware;
using Agents.WebAPI.Configuration;
using AI.Ollama;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;
using Xunit;

namespace AgentEvaluationTests.Usage;

public sealed class OllamaConfigurationTests
{
    private static readonly string[] AgentKeys =
        ["CTO", "SRE", "SoftwareEngineer", "QAEngineer"];

    [Fact]
    public async Task AbsentProviderSelectionPreservesOpenAICompositionAndFinancialAuthority()
    {
        var settings = SyntheticIntegrationTestHost.CreateSettings();
        settings.Remove("Inference:Provider");
        using var requestGuard = new ExternalProviderRequestGuard();
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                SyntheticIntegrationTestHost.Configure(
                    builder,
                    "Production",
                    settings,
                    requestGuard);
            });

        foreach (var key in AgentKeys)
        {
            var client = factory.Services
                .GetRequiredKeyedService<IChatClient>(key);
            Assert.IsType<UsageTrackingChatClient>(client);
        }

        Assert.NotNull(factory.Services.GetService<OpenAIRuntimeSettings>());
        Assert.NotNull(factory.Services.GetService<ImmutableBudgetPolicyCollection>());
        Assert.NotNull(factory.Services.GetService<IModelPricingCatalog>());
        Assert.Null(factory.Services.GetService<OllamaExecutionQuota>());
        Assert.Equal(0, requestGuard.RequestCount);
    }

    [Fact]
    public async Task LocalCompositionResolvesFourKeyedClientsWithoutOpenAIOrFinancialPolicies()
    {
        using var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        var registrations = new List<ServiceDescriptor>();
        var factory = OllamaTestHost.Create(
            "Development",
            new Dictionary<string, string?>
            {
                ["Inference:Provider"] = "Ollama",
                ["Inference:EnableLocalInference"] = "true"
            },
            terminal,
            registrations);
        await using (factory)
        {
            OllamaTestHost.RequireSyntheticClients(factory.Services, terminal);
            var resolvedClients = new List<IChatClient>();
            var resolutionFailures = new List<Exception>();
            foreach (var key in AgentKeys)
            {
                try
                {
                    resolvedClients.Add(factory.Services
                        .GetRequiredKeyedService<IChatClient>(key));
                }
                catch (Exception exception)
                {
                    resolutionFailures.Add(exception);
                }
            }

            var registrationCounts = AgentKeys.ToDictionary(
                key => key,
                key => registrations.Count(descriptor =>
                    descriptor.ServiceType == typeof(IChatClient) &&
                    Equals(descriptor.ServiceKey, key)));
            Assert.Null(factory.Services.GetService<OpenAIRuntimeSettings>());
            Assert.Null(factory.Services.GetService<ImmutableBudgetPolicyCollection>());
            Assert.Null(factory.Services.GetService<IModelPricingCatalog>());
            Assert.Null(factory.Services.GetService<IActualUsageCostCalculator>());
            Assert.Equal(0, terminal.SendCount);
            Assert.True(
                registrationCounts.Values.All(count => count == 1) &&
                resolutionFailures.Count == 0,
                $"Expected one resolvable local client per role. Registration counts: " +
                $"{string.Join(", ", registrationCounts.Select(item => $"{item.Key}={item.Value}"))}; " +
                $"resolution failures: {string.Join(", ", resolutionFailures.Select(error => error.GetType().Name))}.");

            Assert.Equal(AgentKeys.Length, resolvedClients.Count);
            Assert.All(resolvedClients, client =>
            {
                Assert.IsType<UsageTrackingChatClient>(client);
                Assert.Null(client.GetService(typeof(OpenAI.Chat.ChatClient)));
            });
        }
    }

    [Theory]
    [InlineData("Development", "Ollama", null)]
    [InlineData("Production", "Ollama", "true")]
    [InlineData("Development", "Unsupported", "true")]
    public async Task UnauthorizedProviderConfigurationFailsClosedWithoutDispatch(
        string environment,
        string provider,
        string? enabled)
    {
        using var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        var configuration = new Dictionary<string, string?>
        {
            ["Inference:Provider"] = provider,
            ["Inference:EnableLocalInference"] = enabled
        };
        await using var factory = OllamaTestHost.Create(environment, configuration, terminal);

        var exception = Assert.Throws<InvalidOperationException>(() => factory.Services);

        Assert.Equal(
            provider == "Unsupported"
                ? "Unsupported inference provider."
                : "Local inference is not authorized.",
            exception.Message);
        Assert.Equal(0, terminal.SendCount);
    }

    [Fact]
    public async Task LocalCompositionDoesNotExposeAnUnkeyedProviderOrUnknownAgentKey()
    {
        using var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        await using var factory = OllamaTestHost.Create(
            "Development",
            new Dictionary<string, string?>
            {
                ["Inference:Provider"] = "Ollama",
                ["Inference:EnableLocalInference"] = "true"
            }, terminal);
        OllamaTestHost.RequireSyntheticClients(factory.Services, terminal);

        Assert.Null(factory.Services.GetService<IChatClient>());
        var exception = Assert.Throws<InvalidOperationException>(() => factory.Services
            .GetRequiredKeyedService<IChatClient>("unregistered-provider-role"));
        Assert.Contains(typeof(IChatClient).FullName!, exception.Message,
            StringComparison.Ordinal);
        Assert.Equal(0, terminal.SendCount);
    }

    [Fact]
    public async Task UnauthorizedActualHostRequestHasZeroTerminalSends()
    {
        using var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        await using var factory = OllamaTestHost.Create(
            "Development", OllamaTestHost.LocalSettings(), terminal);
        OllamaTestHost.RequireSyntheticClients(factory.Services, terminal);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        using var response = await client.PostAsJsonAsync(
            "/test/workflows/incident",
            new { IncidentDetails = "Synthetic unauthorized incident" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, terminal.SendCount);
    }

    [Fact]
    public async Task AuthenticatedLocalCostEndpointExplicitlyReportsUnavailableCost()
    {
        using var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        await using var factory = OllamaTestHost.Create(
            "Development", OllamaTestHost.LocalSettings(), terminal);
        OllamaTestHost.RequireSyntheticClients(factory.Services, terminal);
        var executionId = Guid.NewGuid();
        factory.Services.GetRequiredService<IUsageRecorder>().Record(
            new TokenUsageRecord(
                Guid.NewGuid(), executionId, null, "CTO", OllamaPolicy.Provider,
                OllamaPolicy.Model, null, null, null, null, null,
                DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, TimeSpan.Zero,
                UsageExecutionStatus.Completed, null, false,
                EmployeeIdentity: "synthetic-employee-cto",
                OrganizationIdentity: "synthetic-organization"));
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);

        using var response = await client.GetAsync(
            $"/test/usage/{executionId}/cost",
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(0, terminal.SendCount);
    }
}
