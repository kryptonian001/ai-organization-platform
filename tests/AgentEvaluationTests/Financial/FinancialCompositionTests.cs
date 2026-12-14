using AgentEvaluationTests.Infrastructure;
using AI.OpenAI.Middleware;
using Microsoft.Extensions.DependencyInjection;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Services.Financial;
using Organization.Contracts.Financial;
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

        var actualCalculator = services
            .GetRequiredService<IActualUsageCostCalculator>();

        var aggregator = services
            .GetRequiredService<IUsageCostAggregator>();

        Assert.IsType<InMemoryModelPricingCatalog>(
            catalog);

        Assert.IsType<UsageCostCalculator>(
            calculator);

        Assert.IsType<ActualUsageCostCalculator>(
            actualCalculator);

        Assert.Same(actualCalculator, services.GetRequiredService<IActualUsageCostCalculator>());
        Assert.IsType<UsageCostAggregator>(
            aggregator);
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