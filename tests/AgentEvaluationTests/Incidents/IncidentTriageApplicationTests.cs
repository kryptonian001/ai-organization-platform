using AgentEvaluationTests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Organization.Application.Security;
using Organization.Application.Services.Incidents;
using Organization.Domain.Incidents;

namespace AgentEvaluationTests.Incidents;

public sealed class IncidentTriageApplicationTests
{
    private const string OrganizationId = "synthetic-organization";
    private const string WebsiteId = "site-pilot";

    public static TheoryData<string> ProviderCases => new()
    {
        "OpenAI",
        "Ollama"
    };

    [Theory]
    [MemberData(nameof(ProviderCases))]
    public void CTOTEST_APPLICATION_DefaultCompositionDeniesTriageWithoutScope(string provider)
    {
        using var guard = new ExternalProviderRequestGuard();
        using var ollama = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        using var factory = CreateProviderFactory(provider, guard, ollama);

        var services = factory.Services;
        var approvedResources = services.GetRequiredService<ApprovedPilotResources>();
        var service = services.GetRequiredService<IncidentTriageService>();

        Assert.NotNull(service);
        Assert.IsType<IncidentTriageService>(service);
        Assert.Null(approvedResources.Scope);

        var observation = new IncidentObservation(
            Guid.Parse("b8a4d3ed-5f3f-4f0e-a4df-f6a0ab80f2f5"),
            Guid.Parse("4fa5a0ec-3bb1-4e82-8f3f-8cb7f405d4d8"),
            OrganizationId,
            WebsiteId,
            new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero),
            WebsiteObservationOutcome.Degraded);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            service.Triage(observation));

        Assert.Equal("No approved pilot resource scope is available", exception.Message);
        Assert.Null(approvedResources.Scope);
        Assert.Equal(0, guard.RequestCount);
        Assert.Equal(0, ollama.SendCount);
    }

    private static WebApplicationFactory<Program> CreateProviderFactory(
        string provider,
        ExternalProviderRequestGuard guard,
        SyntheticOllamaTerminalHandler ollama)
    {
        if (provider == "OpenAI")
        {
            var settings = SyntheticIntegrationTestHost.CreateSettings();
            settings["Inference:Provider"] = "OpenAI";
            return new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder => SyntheticIntegrationTestHost.Configure(
                    builder,
                    "Development",
                    settings,
                    guard));
        }

        if (provider == "Ollama")
        {
            return OllamaTestHost.Create(
                "Development",
                OllamaTestHost.LocalSettings(),
                ollama);
        }

        throw new ArgumentOutOfRangeException(nameof(provider));
    }
}
