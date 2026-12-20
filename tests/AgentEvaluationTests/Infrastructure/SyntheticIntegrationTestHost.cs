using Agents.Runtime.Context;
using Agents.WebAPI.Configuration;
using Agents.WebAPI.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Organization.Application.Interfaces.Employees;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Security;
using Organization.Application.Interfaces.Usage;
using Organization.Application.Services.Financial;
using Organization.Application.Services.Security;
using Organization.Contracts.Financial;
using Organization.Contracts.Security;
using Organization.Infrastructure.Financial;
using System.Collections.Frozen;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Organization.Contracts.Runtime;

namespace AgentEvaluationTests.Infrastructure;

internal static class SyntheticIntegrationTestHost
{
    internal const string PricingPrefix =
        "Financial:Pricing:Entries:0:";

    internal static string ExpectedEmployee(string role) => role switch
    {
        "CTO" => "synthetic-employee-cto",
        "SRE" => "synthetic-employee-sre",
        "SoftwareEngineer" => "synthetic-employee-software",
        "QAEngineer" => "synthetic-employee-qa",
        _ => throw new ArgumentOutOfRangeException(nameof(role))
    };

    internal static Dictionary<string, string?> CreateSettings(
        string? model = "gpt-6-luna",
        string? apiKey = "test-key")
    {
        return new Dictionary<string, string?>
        {
            ["OpenAI:Model"] = model,
            ["OpenAI:ApiKey"] = apiKey,
            ["OpenAI:ProcessingTier"] = "Standard",
            [PricingPrefix + "PricingId"] = "d10ab7f2-1c94-48ec-b48b-5cbcd595f879",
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
            [LocalOperatorAuthenticationHandler.CredentialDigestConfigurationKey] = OperatorCredentialDigest,
        };
    }

    internal static readonly string OperatorToken =
    new('A', 64);

    internal static string OperatorCredentialDigest =>
        Convert.ToHexString(
            SHA256.HashData(
                Convert.FromHexString(OperatorToken)));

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
            RegisterSyntheticFinancialAuthority(services, settings);
            RegisterSyntheticExecutionContext(services);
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

    internal static void RegisterSyntheticFinancialAuthority(
        IServiceCollection services,
        IReadOnlyDictionary<string, string?> settings,
        decimal organizationLimit = 10000m,
        decimal employeeAllocation = 2500m)
    {
        services.RemoveAll<ImmutableBudgetPolicyCollection>();
        services.RemoveAll<IBudgetReservationStore>();
        services.RemoveAll<TrustedRequestCostBoundPolicy>();
        services.RemoveAll<IRequestCostBoundPolicyResolver>();
        services.RemoveAll<IEmployeeDirectoryStore>();


        services.AddSingleton<IEmployeeDirectoryStore, SyntheticEmployeeDirectoryStore>();

        var now = TimeProvider.System.GetUtcNow();
        var period = BudgetPeriod.FromUtc(now);
        var agentEmployees = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["CTO"] = "synthetic-employee-cto",
            ["SRE"] = "synthetic-employee-sre",
            ["SoftwareEngineer"] = "synthetic-employee-software",
            ["QAEngineer"] = "synthetic-employee-qa"
        };
        var mapping = new BudgetIdentityMapping(
            "synthetic-organization",
            agentEmployees,
            agentEmployees.Keys);
        var allocations = agentEmployees.Values.ToFrozenDictionary(
            employee => employee,
            _ => employeeAllocation,
            StringComparer.Ordinal);
        var budgetPolicy = new BudgetPolicyApprovalProvenance(
            Guid.NewGuid(),
            "synthetic-budget-policy-evidence",
            "synthetic-organization",
            period,
            "USD",
            organizationLimit,
            allocations,
            "Synthetic test authority",
            period.StartUtc,
            "synthetic-budget-approval",
            period.StartUtc,
            period.EndExclusiveUtc ?? DateTimeOffset.MaxValue,
            "synthetic-test-registration",
            true,
            false);
        var budgetPolicies = new ImmutableBudgetPolicyCollection(
            "synthetic-organization",
            mapping,
            [budgetPolicy]);
        services.AddSingleton(budgetPolicies);

        var model = settings.TryGetValue("OpenAI:Model", out var configuredModel) &&
                    !string.IsNullOrWhiteSpace(configuredModel)
            ? configuredModel
            : "gpt-6-luna";
        var costPolicy = new RequestCostBoundPolicy(
            Guid.NewGuid(),
            "OpenAI",
            model,
            "Standard",
            "USD",
            16384,
            2048,
            10m,
            10m,
            0m,
            1,
            true,
            now.AddDays(-1),
            now.AddYears(1),
            "synthetic-bound-approval");
        var coverage = new RequestCostBoundCoverageEvidence(
            costPolicy.PolicyId,
            costPolicy.ApprovalReference,
            "synthetic-bound-policy-evidence",
            Enum.GetValues<BillableCostDimension>().ToFrozenSet(),
            "synthetic-coverage-evidence",
            "synthetic-coverage-review",
            now);
        services.AddSingleton(new TrustedRequestCostBoundPolicy(costPolicy, coverage));
        services.AddSingleton<IRequestCostBoundPolicyResolver>(sp =>
            new RequestCostBoundPolicyResolver(
                sp.GetServices<TrustedRequestCostBoundPolicy>(),
                sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<InMemoryBudgetReservationStore>();
        services.AddSingleton<IBudgetReservationStore>(sp =>
            sp.GetRequiredService<InMemoryBudgetReservationStore>());
    }

    internal static void RegisterSyntheticExecutionContext(IServiceCollection services)
    {
        services.RemoveAll<IUsageExecutionContext>();
        services.AddSingleton<IUsageExecutionContext>(sp =>
            new SyntheticUsageExecutionContext(
                sp.GetRequiredService<UsageExecutionContext>()));
    }

    internal static void RegisterSyntheticEmployeeDirectoryStore(IServiceCollection services)
    {
        services.RemoveAll<IEmployeeDirectoryStore>();
        services.AddSingleton<IEmployeeDirectoryStore, SyntheticEmployeeDirectoryStore>();
    }

    internal static void RegisterSyntheticPricingScheduleValidator(IServiceCollection services)
    {
        services.RemoveAll<IApprovedPricingScheduleValidator>();
        services.AddSingleton<IApprovedPricingScheduleValidator>(
            _ => new SyntheticPricingScheduleValidator("gpt-6-luna"));
    }

    internal static void RegisterSyntheticInputTokenBoundCalculator(
        IServiceCollection services,
        long maximumInputTokens = 1024)
    {
        services.RemoveAll<IInputTokenBoundCalculator>();
        services.AddSingleton<IInputTokenBoundCalculator>(
            new SyntheticInputTokenBoundCalculator(maximumInputTokens));
    }

    internal static void RegisterTerminalHandler(
        IServiceCollection services,
        HttpMessageHandler handler)
    {
        services.RemoveAll<HttpMessageHandler>();
        services.AddSingleton(handler);
    }

    internal static HttpClient CreateOperatorClient(
    WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),

                AllowAutoRedirect = false
            });

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer",
                OperatorToken);

        return client;
    }
}

internal sealed class SyntheticUsageExecutionContext(
    UsageExecutionContext inner) : IUsageExecutionContext
{
    private static readonly Guid SyntheticExecutionId =
        Guid.Parse("aa5b7df8-504e-4e56-9a9d-bcb9bb338870");

    public IDisposable BeginScope(Guid executionId, Guid? assignmentId = null) =>
        inner.BeginScope(executionId, assignmentId);

    public UsageExecutionContextSnapshot GetCurrentSnapshot()
    {
        var snapshot = inner.GetCurrentSnapshot();
        return snapshot.ExecutionId is null
            ? new UsageExecutionContextSnapshot(SyntheticExecutionId, null)
            : snapshot;
    }
    public IDisposable BeginAdvisoryScope(
    Guid executionId,
    AdvisoryExecutionOrigin origin)
    {
        return inner.BeginAdvisoryScope(
            executionId,
            origin);
    }

    public ExecutionScopeSnapshot GetExecutionScopeSnapshot()
    {
        var snapshot = inner.GetExecutionScopeSnapshot();

        return snapshot.Correlation.ExecutionId is null
            ? new ExecutionScopeSnapshot(
                GetCurrentSnapshot(),
                null)
            : snapshot;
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
