using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenAI;
using System.ClientModel.Primitives;

namespace AgentEvaluationTests.Infrastructure;

internal sealed class CheckedInPricingWebApplicationFactory
    : WebApplicationFactory<Program>
{
    private readonly RejectingProviderHandler _providerHandler =
        new();

    public int BlockedProviderRequestCount =>
        _providerHandler.BlockedRequestCount;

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
            // Remove the application's default provider options.
            services.RemoveAll<OpenAIClientOptions>();

            // Register a transport that cannot transmit
            // requests to an external provider.
            services.AddSingleton(
                new OpenAIClientOptions
                {
                    RetryPolicy = new System.ClientModel.Primitives.ClientRetryPolicy(0),
                    Transport =
                        new HttpClientPipelineTransport(
                            new HttpClient(
                                _providerHandler))
                });
        });
    }

    private sealed class RejectingProviderHandler
        : HttpMessageHandler
    {
        private int _blockedRequestCount;

        public int BlockedRequestCount =>
            Volatile.Read(ref _blockedRequestCount);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(
                ref _blockedRequestCount);

            throw new InvalidOperationException(
                "External provider requests are forbidden " +
                "during checked-in pricing verification.");
        }

        protected override HttpResponseMessage Send(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(
                ref _blockedRequestCount);

            throw new InvalidOperationException(
                "External provider requests are forbidden " +
                "during checked-in pricing verification.");
        }
    }
}