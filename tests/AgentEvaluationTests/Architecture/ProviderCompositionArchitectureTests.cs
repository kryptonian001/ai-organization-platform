using System.Xml.Linq;
using Agents.Runtime.Context;
using AI.OpenAI;
using AI.OpenAI.Middleware;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using AgentEvaluationTests.Infrastructure;
using AgentEvaluationTests.Usage;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Security;
using Organization.Application.Interfaces.Usage;
using Organization.Application.Services.Financial;
using Organization.Application.Services.Security;
using Organization.Contracts.Security;

namespace AgentEvaluationTests.Architecture;

public sealed class ProviderCompositionArchitectureTests
{
    [Fact]
    public void ProviderAndHostProjectDependenciesRespectTheAdapterBoundary()
    {
        var root = FindRepositoryRoot();
        var providerProject = XDocument.Load(
            Path.Combine(root, "src", "AI.OpenAI", "AI.OpenAI.csproj"));
        var webApiProject = XDocument.Load(
            Path.Combine(root, "src", "Agents.WebAPI", "Agents.WebAPI.csproj"));

        var providerReferences = providerProject
            .Descendants("ProjectReference")
            .Select(reference => (string?)reference.Attribute("Include") ?? "")
            .ToArray();
        var providerPackages = PackageNames(providerProject);
        var webApiReferences = webApiProject
            .Descendants("ProjectReference")
            .Select(reference => (string?)reference.Attribute("Include") ?? "")
            .ToArray();
        var webApiPackages = PackageNames(webApiProject);

        Assert.Equal(2, providerReferences.Length);
        Assert.Contains(@"..\Organization.Application\Organization.Application.csproj", providerReferences);
        Assert.Contains(@"..\Organization.Contracts\Organization.Contracts.csproj", providerReferences);
        Assert.Contains("OpenAI", providerPackages);
        Assert.Contains("Microsoft.Extensions.AI.OpenAI", providerPackages);
        Assert.Contains(
            webApiReferences,
            reference => reference.Contains("AI.OpenAI.csproj", StringComparison.Ordinal));
        Assert.DoesNotContain(
            webApiPackages,
            package => package.Contains("OpenAI", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void TransportFactoryIsRegisteredOnceAsSingleton()
    {
        var services = new ServiceCollection();
        services.AddOpenAIProviderClients(
            ["CTO"], _ => new OpenAIProviderSettings("gpt-6-luna", "synthetic-test-key"));

        var registration = Assert.Single(services,
            descriptor => descriptor.ServiceType == typeof(AI.OpenAI.Transport.OpenAITransportFactory));
        Assert.Equal(ServiceLifetime.Singleton, registration.Lifetime);
    }

    [Fact]
    public async Task ProviderRegistrationUsesInjectedTerminalHandlerAndEnforcesTier()
    {
        var handler = new SyntheticOpenAIResponseHandler(
        [
            (SyntheticOpenAIResponses.Completion(), "application/json")
        ]);
        var services = new ServiceCollection();
        services.AddOpenAIProviderClients(
            ["CTO"],
            _ => new OpenAIProviderSettings("gpt-6-luna", "synthetic-test-key"));

        services.AddSingleton(new OutputTokenLimitPolicy(2048));

        var requestPolicy = SyntheticRequestPolicy.Create();

        services.AddSingleton(requestPolicy);

        services.AddSingleton<TimeProvider>(
            TimeProvider.System);

        services.AddSingleton<
            IProviderRequestPolicyEvaluator,
            ProviderRequestPolicyEvaluator>();
        services.AddSingleton(SyntheticRequestPolicy.CreateInputBoundEvaluator());
        var settings = SyntheticIntegrationTestHost.CreateSettings();
        SyntheticIntegrationTestHost.RegisterSyntheticFinancialAuthority(services, settings);
        services.AddSingleton<IRequestCostBoundCalculator, RequestCostBoundCalculator>();
        services.AddSingleton<IBudgetReservationService, BudgetReservationService>();
        services.AddSingleton<UsageExecutionContext>();
        services.AddSingleton<IUsageExecutionContext>(sp =>
            sp.GetRequiredService<UsageExecutionContext>());
        SyntheticIntegrationTestHost.RegisterSyntheticExecutionContext(services);

        var authorizationContext =
            new ProviderRequestAuthorizationContext(
                TimeProvider.System,
                SyntheticRequestPolicy.CreateEvaluator());

        services.AddSingleton<IProviderRequestAuthorizationContext>(
            authorizationContext);
        services.AddSingleton<IBudgetProviderRequestAuthorizationContext>(
            authorizationContext);
        SyntheticIntegrationTestHost.RegisterTerminalHandler(
            services,
            handler);

        using var provider = services.BuildServiceProvider();
        var client = provider.GetRequiredKeyedService<
            OpenAIProcessingTierChatClient>("CTO");
        var now = TimeProvider.System.GetUtcNow();
        var executionId = Guid.NewGuid();
        using var executionScope = provider.GetRequiredService<UsageExecutionContext>()
            .BeginScope(executionId);
        using var authorization = authorizationContext.BeginScope(
            new ProviderRequestAuthorization(
                Guid.NewGuid(),
                ExecutionId: executionId,
                AssignmentId: null,
                AgentName: "CTO",
                Provider: "OpenAI",
                Model: "gpt-6-luna",
                ProcessingTier: "Standard",
                MaximumOutputTokens: 2048,
                IsStreaming: false,
                IssuedAt: now,
                ExpiresAt: now.AddMinutes(2),
                RequestOccurredAtUtc: now));

        var response = await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic provider composition test.")],
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("Synthetic response", response.Text);
        OpenAIProcessingTierTests.AssertRequest(
            Assert.Single(handler.Requests),
            streaming: false);
        Assert.Null(provider.GetService<IChatClient>());
    }

    private static string[] PackageNames(XDocument project) =>
        project.Descendants("PackageReference")
            .Select(reference => (string?)reference.Attribute("Include") ?? "")
            .ToArray();

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null
               && !File.Exists(Path.Combine(
                   directory.FullName,
                   "src",
                   "AI.OpenAI",
                   "AI.OpenAI.csproj")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName
            ?? throw new DirectoryNotFoundException(
                "Could not locate the repository root from the test output directory.");
    }
}
