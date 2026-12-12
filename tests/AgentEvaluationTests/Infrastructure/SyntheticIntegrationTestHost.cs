using Agents.WebAPI.Configuration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Organization.Application.Interfaces.Security;
using Organization.Application.Services.Security;
using Organization.Contracts.Security;
using Organization.Application.Interfaces.Financial;
using Organization.Contracts.Financial;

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
            [PricingPrefix + "SourceReference"] = "https://example.invalid/test-pricing",
            ["Financial:Pricing:Snapshots:0:PricingId"] = "7b18f511-b0b9-467c-a177-be609a234a3f",
            ["Financial:Pricing:Snapshots:0:Provider"] = "OpenAI",
            ["Financial:Pricing:Snapshots:0:Model"] = model,
            ["Financial:Pricing:Snapshots:0:ProcessingTier"] = "Standard",
            ["Financial:Pricing:Snapshots:0:Region"] = "Global",
            ["Financial:Pricing:Snapshots:0:Currency"] = "USD",
            ["Financial:Pricing:Snapshots:0:MinimumInputTokens"] = "0",
            ["Financial:Pricing:Snapshots:0:MaximumInputTokens"] = "272000",
            ["Financial:Pricing:Snapshots:0:MaximumSupportedInputTokens"] = "272000",
            ["Financial:Pricing:Snapshots:0:InputPricePerMillionTokens"] = "2.50",
            ["Financial:Pricing:Snapshots:0:CachedInputPricePerMillionTokens"] = "0.50",
            ["Financial:Pricing:Snapshots:0:OutputPricePerMillionTokens"] = "10.00",
            ["Financial:Pricing:Snapshots:0:CacheWritePrices:ThirtyMinutes"] = "1.25",
            ["Financial:Pricing:Snapshots:0:BillingProfile"] = "StandardTextTokens",
            ["Financial:Pricing:Snapshots:0:RegionEligibility"] = "Supported",
            ["Financial:Pricing:Snapshots:0:Authorization"] = "ExecutionApproved",
            ["Financial:Pricing:Snapshots:0:SourceReference"] = "https://example.invalid/test-pricing-snapshot",
            ["Financial:Pricing:Snapshots:0:VerifiedAt"] = "2025-12-30T00:00:00Z",
            ["Financial:Pricing:Snapshots:0:ApprovedBy"] = "SyntheticTestApprover",
            ["Financial:Pricing:Snapshots:0:ApprovedAt"] = "2025-12-31T00:00:00Z",
            ["Financial:Pricing:Snapshots:0:ApprovalReference"] = "SYNTHETIC-TEST-APPROVAL",
            ["Financial:Pricing:Snapshots:0:EffectiveFrom"] = "2026-01-01T00:00:00Z",
            ["Security:ProviderRequestPolicy:Provider"] = "OpenAI",
            ["Security:ProviderRequestPolicy:Model"] = model,
            ["Security:ProviderRequestPolicy:ProcessingTier"] = "Standard",
            ["Security:ProviderRequestPolicy:MaximumOutputTokens"] =  "2048",
            ["Security:ProviderRequestPolicy:MaximumAuthorizationLifetimeSeconds"] =  "120",
            ["Security:ProviderRequestPolicy:AllowStreaming"] = "true",
            ["Security:ProviderRequestPolicy:AllowNonStreaming"] = "true",
            ["Security:ProviderRequestPolicy:MaximumInputTokens"] = "16384",
            ["Security:InputTokenEstimationPolicy:Mode"] = "VerifiedOnly",
            ["Security:InputTokenEstimationPolicy:SafetyPercentage"] = "125",
            ["Security:InputTokenEstimationPolicy:FramingAllowanceTokens"] = "256",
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
            RegisterSyntheticPricingScheduleValidator(services);
            var guard = requestGuard ?? new ExternalProviderRequestGuard();
            services.AddSingleton(guard);
            services.TryAddSingleton(TimeProvider.System);
            services.TryAddSingleton(SyntheticRequestPolicy.Create());
            services.TryAddSingleton(SyntheticRequestPolicy.CreateVerifiedOnlyEstimationPolicy());
            services.TryAddSingleton<IProviderRequestPolicyEvaluator>(sp =>
                new ProviderRequestPolicyEvaluator(
                    sp.GetRequiredService<ProviderRequestPolicy>(),
                    sp.GetRequiredService<TimeProvider>()));
            RegisterTerminalHandler(services, guard);
            RegisterSyntheticInputTokenBoundCalculator(services);
        });
    }

    internal static void RegisterSyntheticPricingScheduleValidator(IServiceCollection services)
    {
        services.RemoveAll<IApprovedPricingScheduleValidator>();
        services.AddSingleton<IApprovedPricingScheduleValidator, SyntheticPricingScheduleValidator>();
    }

    internal static void RegisterSyntheticInputTokenBoundCalculator(
        IServiceCollection services)
    {
        services.RemoveAll<IInputTokenBoundCalculator>();
        services.AddSingleton<IInputTokenBoundCalculator, SyntheticInputTokenBoundCalculator>();
    }

    internal static void RegisterTerminalHandler(
        IServiceCollection services,
        HttpMessageHandler handler)
    {
        services.RemoveAll<HttpMessageHandler>();
        services.AddSingleton(handler);
    }
}

internal sealed class SyntheticPricingScheduleValidator : IApprovedPricingScheduleValidator
{
    public void Validate(IReadOnlyList<ModelPricingSnapshot> activeSnapshots)
    {
        ArgumentNullException.ThrowIfNull(activeSnapshots);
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
