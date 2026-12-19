using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using AI.OpenAI.Middleware;
using AI.OpenAI.Transport;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Organization.Application.Interfaces.Employees;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Security;
using Organization.Application.Services.Financial;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;
using Organization.Infrastructure.Financial;
using Xunit;

namespace AgentEvaluationTests.Financial;

public sealed class FinancialCompositionTests
{
    [Fact]
    public async Task
        FIN_DI_001_ResolvesActualFinancialServices()
    {
        await using var factory =
            new FinancialWebApplicationFactory();

        var services = factory.Services;

        var catalog = services
            .GetRequiredService<IModelPricingCatalog>();

        var calculator = services
            .GetRequiredService<IUsageCostCalculator>();

        var estimatedCalculator = services
            .GetRequiredService<IEstimatedUsageCostCalculator>();

        var actualCalculator = services
            .GetRequiredService<IActualUsageCostCalculator>();

        var aggregator = services
            .GetRequiredService<IUsageCostAggregator>();

        Assert.IsType<InMemoryModelPricingCatalog>(
            catalog);

        Assert.IsType<UsageCostCalculator>(
            calculator);

        Assert.IsType<EstimatedUsageCostCalculator>(
            estimatedCalculator);

        Assert.IsType<ActualUsageCostCalculator>(
            actualCalculator);

        Assert.Same(actualCalculator, services.GetRequiredService<IActualUsageCostCalculator>());
        Assert.IsType<UsageCostAggregator>(
            aggregator);
    }

    [Fact]
    public async Task FIN_BUDGET_C_CompositionSharesFinancialAuthorityAcrossKeyedClients()
    {
        await using var factory = new FinancialWebApplicationFactory();
        var services = factory.Services;
        var baseAuthorization = services.GetRequiredService<IProviderRequestAuthorizationContext>();
        var budgetAuthorization = services.GetRequiredService<IBudgetProviderRequestAuthorizationContext>();
        var store = services.GetRequiredService<IBudgetReservationStore>();
        var concreteStore = services.GetRequiredService<InMemoryBudgetReservationStore>();
        var reservationService = services.GetRequiredService<IBudgetReservationService>();
        var transportFactory = services.GetRequiredService<OpenAITransportFactory>();

        Assert.Same(baseAuthorization, budgetAuthorization);
        Assert.Same(store, concreteStore);
        Assert.IsType<BudgetReservationService>(reservationService);
        Assert.Same(transportFactory, services.GetRequiredService<OpenAITransportFactory>());
        foreach (var role in new[] { "CTO", "SRE", "SoftwareEngineer", "QAEngineer" })
        {
            Assert.NotNull(services.GetRequiredKeyedService<OpenAIProcessingTierChatClient>(role));
            Assert.Same(transportFactory, services.GetRequiredService<OpenAITransportFactory>());
        }
    }

    [Fact]
    public async Task FIN_BUDGET_C_MissingApprovedAuthorityBlocksApplicationStartup()
    {
        var settings = SyntheticIntegrationTestHost.CreateSettings();
        using var guard = new ExternalProviderRequestGuard();
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");
                builder.ConfigureAppConfiguration((_, configuration) =>
                {
                    configuration.Sources.Clear();
                    configuration.AddInMemoryCollection(settings);
                });
                builder.ConfigureTestServices(services =>
                {
                    SyntheticIntegrationTestHost.RegisterSyntheticEmployeeDirectoryStore(services);
                    SyntheticIntegrationTestHost.RegisterSyntheticPricingScheduleValidator(services);
                    SyntheticIntegrationTestHost.RegisterSyntheticInputTokenBoundCalculator(services);
                    SyntheticIntegrationTestHost.RegisterTerminalHandler(services, guard);
                });
            });

        var exception = Assert.Throws<InvalidOperationException>(() => factory.Services);
        Assert.Contains("No explicitly approved organization budget policy", exception.Message);
        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task EST_DI_006_EstimatorUsesComposedCatalogWithoutProviderCalls()
    {
        var guard = new ExternalProviderRequestGuard();
        await using var factory = new FinancialWebApplicationFactory
        {
            RequestGuard = guard
        };
        var services = factory.Services;
        var catalog = services.GetRequiredService<IModelPricingCatalog>();
        var calculator = services.GetRequiredService<IEstimatedUsageCostCalculator>();
        var occurredAt = new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero);
        var usage = new TokenUsageRecord(
            RequestId: Guid.NewGuid(),
            ExecutionId: null,
            AssignmentId: null,
            AgentName: "CTO",
            Provider: "OpenAI",
            RequestedModel: FinancialWebApplicationFactory.TestModel,
            ActualModel: FinancialWebApplicationFactory.TestModel,
            InputTokens: 100,
            OutputTokens: 10,
            TotalTokens: 110,
            CachedInputTokens: 0,
            StartedAt: occurredAt,
            CompletedAt: occurredAt.AddSeconds(1),
            Duration: TimeSpan.FromSeconds(1),
            Status: UsageExecutionStatus.Completed,
            ErrorType: null,
            IsStreaming: false,
            RequestedProcessingTier: ProcessingTiers.Standard,
            ActualProcessingTier: ProcessingTiers.Standard,
            CacheWriteTokens: 0,
            MetadataEvidence: new BillingMetadataEvidence(
                new(100, BillingEvidenceStatus.Available, BillingEvidenceSource.MicrosoftExtensionsAi),
                new(10, BillingEvidenceStatus.Available, BillingEvidenceSource.MicrosoftExtensionsAi),
                new(110, BillingEvidenceStatus.Available, BillingEvidenceSource.MicrosoftExtensionsAi),
                new(0, BillingEvidenceStatus.Available, BillingEvidenceSource.MicrosoftExtensionsAi),
                new(0, BillingEvidenceStatus.Available, BillingEvidenceSource.VerifiedRawProviderResponse),
                new(null, BillingEvidenceStatus.Missing, BillingEvidenceSource.MicrosoftExtensionsAi),
                BillingEvidenceStatus.Available,
                BillingEvidenceStatus.Available,
                true,
                true,
                true,
                BillingEvidenceSource.MicrosoftExtensionsAi),
            PricingRegion: "Global",
            Currency: "USD");

        var estimate = calculator.Calculate(usage, occurredAt.AddMinutes(1));
        var resolved = catalog.Resolve(new ModelPricingQuery(
            "OpenAI",
            FinancialWebApplicationFactory.TestModel,
            ProcessingTiers.Standard,
            "Global",
            "USD",
            100,
            occurredAt,
            PricingPurpose.Estimation));

        Assert.Equal(UsageCostStatus.Estimated, estimate.Status);
        Assert.Equal(PricingResolutionStatus.Found, resolved.Status);
        Assert.Equal(resolved.Snapshot!.PricingId, estimate.PricingId);
        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task
        FIN_DI_002_ConfiguredModelPricingAvailable()
    {
        await using var factory =
            new FinancialWebApplicationFactory();

        var catalog = factory.Services
            .GetRequiredService<IModelPricingCatalog>();

        var pricing = catalog.Find(
            "OpenAI",
            FinancialWebApplicationFactory.TestModel,
            ProcessingTiers.Standard,
            DateTimeOffset.UtcNow);

        Assert.NotNull(pricing);

        Assert.Equal(
            2.50m,
            pricing.InputPricePerMillionTokens);

        Assert.Equal(
            0.50m,
            pricing.CachedInputPricePerMillionTokens);

        Assert.Equal(
            10m,
            pricing.OutputPricePerMillionTokens);

        Assert.Equal(
            "StandardTextTokens",
            pricing.BillingProfile);

        Assert.Equal("USD", pricing.Currency);

        Assert.NotNull(pricing.VerifiedAt);
    }

    [Fact]
    public async Task
        FIN_DI_003_UnknownModelNotPriced()
    {
        await using var factory =
            new FinancialWebApplicationFactory();

        var catalog = factory.Services
            .GetRequiredService<IModelPricingCatalog>();

        var pricing = catalog.Find(
            "OpenAI",
            "unregistered-model",
            ProcessingTiers.Standard,
            DateTimeOffset.UtcNow);

        Assert.Null(pricing);
    }

    [Fact]
    public async Task
        FIN_DI_004_UnknownConfiguredModelRejectsStartup()
    {
        var overrides =
            new Dictionary<string, string?>
            {
                ["OpenAI:Model"] =
                    "unregistered-model"
            };

        using var requestGuard = new ExternalProviderRequestGuard();
        await using var factory =
            new FinancialWebApplicationFactory(
                configurationOverrides: overrides)
            {
                RequestGuard = requestGuard
            };

        var exception = Record.Exception(
            () =>
            {
                _ = factory.Services;
            });

        Assert.NotNull(exception);

        Assert.Contains(
            "Only the OpenAI model 'gpt-6-luna' is authorized.",
            exception.ToString(),
            StringComparison.Ordinal);
        Assert.Equal(0, requestGuard.RequestCount);
    }

    [Fact]
    public async Task
        FIN_DI_005_FuturePricingRejectsStartup()
    {
        var futureDate =
            DateTimeOffset.UtcNow
                .AddYears(10)
                .ToString("O");

        var overrides =
            new Dictionary<string, string?>
            {
                [
                    FinancialWebApplicationFactory
                        .PricingPrefix +
                    "EffectiveFrom"
                ] = futureDate
            };

        await using var factory =
            new FinancialWebApplicationFactory(
                configurationOverrides: overrides);

        var exception = Record.Exception(
            () =>
            {
                _ = factory.Services;
            });

        Assert.NotNull(exception);

        AssertPricingStartupFailure(
            exception,
            FinancialWebApplicationFactory.TestModel);
    }

    private static void AssertPricingStartupFailure(
        Exception exception,
        string expectedModel)
    {
        var expectedMessage =
            $"No effective pricing definition exists " +
            $"for the configured OpenAI model " +
            $"'{expectedModel}' and processing tier '{ProcessingTiers.Standard}'.";

        Exception? current = exception;

        while (current is not null)
        {
            if (current is InvalidOperationException &&
                current.Message == expectedMessage)
            {
                return;
            }

            current = current.InnerException;
        }

        Assert.Fail(
            $"Expected pricing startup failure: " +
            $"{expectedMessage}{Environment.NewLine}" +
            $"Actual exception: {exception}");
    }

    [Fact]
    public async Task BOUND_023_ResolvesActualCostBoundCalculator()
    {
        await using var factory =
            new FinancialWebApplicationFactory();

        var calculator = factory.Services
            .GetRequiredService<IRequestCostBoundCalculator>();

        Assert.IsType<RequestCostBoundCalculator>(calculator);

        var secondResolution = factory.Services
            .GetRequiredService<IRequestCostBoundCalculator>();

        Assert.Same(calculator, secondResolution);
    }

    [Fact]
    public async Task BND2B_015_ResolvesApprovedHostPolicy()
    {
        await using var factory =
            new FinancialWebApplicationFactory();

        var policy = factory.Services
            .GetRequiredService<OutputTokenLimitPolicy>();

        Assert.Equal(
            2048,
            policy.MaximumOutputTokens);

        var secondResolution = factory.Services
            .GetRequiredService<OutputTokenLimitPolicy>();

        Assert.Same(policy, secondResolution);
    }
}