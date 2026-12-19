using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AgentEvaluationTests.Infrastructure;

internal sealed class CheckedInPricingWebApplicationFactory
    : WebApplicationFactory<Program>
{
    private readonly ExternalProviderRequestGuard _providerHandler =
        new();

    public int BlockedProviderRequestCount =>
        _providerHandler.RequestCount;

    internal bool UseSyntheticInputTokenBoundCalculator { get; init; }

    protected override void ConfigureWebHost(
        IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        builder.ConfigureAppConfiguration(
            (_, configuration) =>
            {
                // Prevent external configuration overrides.
                configuration.Sources.Clear();

                configuration
                    .SetBasePath(AppContext.BaseDirectory)
                    .AddJsonFile(
                        "Configuration/CheckedInAppSettings.json",
                        optional: false,
                        reloadOnChange: false)
                    .AddInMemoryCollection(
                        new Dictionary<string, string?>
                        {
                            ["OpenAI:ApiKey"] =
                                "synthetic-test-key"
                        });
            });

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(_providerHandler);
            SyntheticIntegrationTestHost.RegisterSyntheticFinancialAuthority(
                services,
                SyntheticIntegrationTestHost.CreateSettings());
            SyntheticIntegrationTestHost.RegisterSyntheticExecutionContext(services);
            SyntheticIntegrationTestHost.RegisterTerminalHandler(
                services,
                _providerHandler);
            if (UseSyntheticInputTokenBoundCalculator)
            {
                SyntheticIntegrationTestHost.RegisterSyntheticInputTokenBoundCalculator(services);
            }
        });
    }
}