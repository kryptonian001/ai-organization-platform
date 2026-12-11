using System.ClientModel.Primitives;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenAI;

namespace AgentEvaluationTests.Infrastructure;

internal static class SyntheticIntegrationTestHost
{
    internal const string PricingPrefix =
        "Financial:Pricing:Entries:0:";

    internal static Dictionary<string, string?> CreateSettings(
        string? model = "gpt-6-luna",
        string? apiKey = "test-key")
    {
        return new Dictionary<string, string?>
        {
            ["OpenAI:Model"] = model,
            ["OpenAI:ApiKey"] = apiKey,
            ["OpenAI:ProcessingTier"] = "Standard",
            [PricingPrefix + "PricingId"] =
                "d10ab7f2-1c94-48ec-b48b-5cbcd595f879",
            [PricingPrefix + "Provider"] = "OpenAI",
            [PricingPrefix + "Model"] = model,
            [PricingPrefix + "Currency"] = "USD",
            [PricingPrefix + "InputPricePerMillionTokens"] = "2.50",
            [PricingPrefix + "CachedInputPricePerMillionTokens"] = "0.50",
            [PricingPrefix + "OutputPricePerMillionTokens"] = "10.00",
            [PricingPrefix + "EffectiveFrom"] = "2026-01-01T00:00:00Z",
            [PricingPrefix + "VerifiedAt"] = "2025-12-30T00:00:00Z",
            [PricingPrefix + "BillingProfile"] = "StandardTextTokens",
            [PricingPrefix + "ProcessingTier"] = "Standard",
            [PricingPrefix + "ApprovedBy"] = "SyntheticTestApprover",
            [PricingPrefix + "ApprovedAt"] = "2025-12-31T00:00:00Z",
            [PricingPrefix + "ApprovalReference"] = "SYNTHETIC-TEST-APPROVAL",
            [PricingPrefix + "RequiresAdditionalBillingReconciliation"] = "false",
            [PricingPrefix + "SourceReference"] =
                "https://example.invalid/test-pricing"
        };
    }

    internal static void Configure(
        IWebHostBuilder builder,
        string environment,
        IReadOnlyDictionary<string, string?> settings,
        ExternalProviderRequestGuard? requestGuard = null)
    {
        builder.UseEnvironment(environment);
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.Sources.Clear();
            configuration.AddInMemoryCollection(settings);
        });

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<OpenAIClientOptions>();
            if (requestGuard is null)
            {
                services.AddSingleton<ExternalProviderRequestGuard>();
            }
            else
            {
                services.AddSingleton(requestGuard);
            }
            services.AddSingleton<OpenAIClientOptions>(sp =>
                new OpenAIClientOptions
                {
                    RetryPolicy = new System.ClientModel.Primitives.ClientRetryPolicy(0),
                    Transport = new HttpClientPipelineTransport(
                        new HttpClient(
                            sp.GetRequiredService<ExternalProviderRequestGuard>(),
                            disposeHandler: false))
                });
        });
    }
}

internal sealed class ExternalProviderRequestGuard : HttpMessageHandler
{
    private int _requestCount;

    internal int RequestCount => Volatile.Read(ref _requestCount);

    protected override HttpResponseMessage Send(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        throw BlockRequest();
    }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        throw BlockRequest();
    }

    private ExternalProviderRequestBlockedException BlockRequest()
    {
        Interlocked.Increment(ref _requestCount);
        return new ExternalProviderRequestBlockedException();
    }
}

internal sealed class ExternalProviderRequestBlockedException()
    : HttpRequestException(
        "Outbound provider HTTP requests are disabled in integration tests.");
