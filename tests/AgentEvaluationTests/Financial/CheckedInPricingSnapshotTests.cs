using AgentEvaluationTests.Infrastructure;
using Agents.WebAPI.Configuration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Organization.Application.Interfaces.Financial;
using Organization.Contracts.Financial;
using Organization.Infrastructure.Financial;

namespace AgentEvaluationTests.Financial;

public sealed class CheckedInPricingSnapshotTests
{
    private static readonly DateTimeOffset Effective =
        DateTimeOffset.Parse("2026-12-12T20:16:00.5845382Z");

    private static ConfigurationRoot Configuration(
        IDictionary<string, string?>? overrides = null) =>
        (ConfigurationRoot)new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("Configuration/CheckedInAppSettings.json", optional: false)
            .AddInMemoryCollection(overrides ?? new Dictionary<string, string?>())
            .Build();

    private static ModelPricingQuery Query(long? tokens, string tier = "Standard",
        string region = "Global", PricingPurpose purpose = PricingPurpose.Execution,
        DateTimeOffset? at = null) =>
        new("OpenAI", "gpt-6-luna", tier, region, "USD", tokens, at ?? Effective, purpose);

    private static InMemoryModelPricingCatalog Catalog(IConfiguration configuration) =>
        new(ModelPricingConfiguration.Load(configuration),
            ModelPricingConfiguration.LoadSnapshots(configuration));

    [Theory]
    [InlineData(0, "0.10", "0.01", "0.125", "0.50")]
    [InlineData(271999, "0.10", "0.01", "0.125", "0.50")]
    [InlineData(272000, "0.10", "0.01", "0.125", "0.50")]
    [InlineData(272001, "0.20", "0.02", "0.25", "0.75")]
    [InlineData(922000, "0.20", "0.02", "0.25", "0.75")]
    public void ApprovedStandardScheduleResolvesAtExactBoundaries(
        long tokens, decimal input, decimal cached, decimal write, decimal output)
    {
        using var configuration = Configuration();
        var result = Catalog(configuration).Resolve(Query(tokens));

        Assert.Equal(PricingResolutionStatus.Found, result.Status);
        var snapshot = Assert.IsType<ModelPricingSnapshot>(result.Snapshot);
        Assert.Equal(input, snapshot.InputPricePerMillionTokens);
        Assert.Equal(cached, snapshot.CachedInputPricePerMillionTokens);
        Assert.Equal(output, snapshot.OutputPricePerMillionTokens);
        Assert.Equal(write, snapshot.FindCacheWritePrice(CacheWriteRetention.ThirtyMinutes).PricePerMillionTokens);
        Assert.Null(snapshot.ProviderEffectiveFrom);
        Assert.Equal("https://github.com/kryptonian001/ai-organization-platform/issues/107#issuecomment-7646883723",
            snapshot.ApprovalReference);
    }

    [Fact]
    public void MissingUnknownAndUnauthorizedDimensionsDoNotFallBack()
    {
        using var configuration = Configuration();
        var catalog = Catalog(configuration);

        Assert.Equal(PricingResolutionStatus.Invalid, catalog.Resolve(Query(null)).Status);
        Assert.Equal(PricingResolutionStatus.Invalid, catalog.Resolve(Query(-1)).Status);
        Assert.Equal(PricingResolutionStatus.Missing, catalog.Resolve(Query(922001)).Status);
        Assert.Equal(PricingResolutionStatus.Missing, catalog.Resolve(Query(0, region: "EU")).Status);
        Assert.Equal(PricingResolutionStatus.Invalid, catalog.Resolve(Query(0, tier: "Flex")).Status);
        Assert.Equal(PricingResolutionStatus.Invalid, catalog.Resolve(Query(0, tier: "Batch")).Status);
        Assert.Equal(PricingResolutionStatus.Missing, catalog.Resolve(Query(0, at: Effective.AddTicks(-1))).Status);
        Assert.Equal(PricingResolutionStatus.Unauthorized, catalog.Resolve(Query(0, tier: "Fast")).Status);
        var fast = catalog.Resolve(Query(0, tier: "Fast", purpose: PricingPurpose.Estimation));
        Assert.Equal(PricingResolutionStatus.Found, fast.Status);
        Assert.Equal(CacheWritePriceStatus.Missing,
            fast.Snapshot!.FindCacheWritePrice(CacheWriteRetention.ThirtyMinutes).Status);
        Assert.Equal(CacheWritePriceStatus.Unsupported,
            fast.Snapshot.FindCacheWritePrice(CacheWriteRetention.TwelveHours).Status);
    }

    [Fact]
    public async Task ActualApplicationUsesConfiguredCatalogWithoutProviderRequests()
    {
        await using var factory = new CheckedInPricingWebApplicationFactory();
        var catalog = factory.Services.GetRequiredService<IModelPricingCatalog>();
        var shortPrice = catalog.Resolve(Query(272000));
        var longPrice = catalog.Resolve(Query(272001));

        Assert.IsType<InMemoryModelPricingCatalog>(catalog);
        Assert.Equal(PricingResolutionStatus.Found, shortPrice.Status);
        Assert.Equal(PricingResolutionStatus.Found, longPrice.Status);
        Assert.NotEqual(shortPrice.Snapshot!.PricingId, longPrice.Snapshot!.PricingId);
        Assert.Equal(0, factory.BlockedProviderRequestCount);
    }

    [Theory]
    [InlineData("PricingId", "not-a-guid")]
    [InlineData("InputPricePerMillionTokens", "0.12345678901234567890123456789")]
    [InlineData("InputPricePerMillionTokens", "-1")]
    [InlineData("Currency", "usd")]
    [InlineData("MaximumInputTokens", "272001")]
    [InlineData("Authorization", "NotAnAuthorization")]
    public void InvalidCheckedInSnapshotIsRejected(string key, string value)
    {
        using var configuration = Configuration(new Dictionary<string, string?>
        {
            [$"Financial:Pricing:Snapshots:0:{key}"] = value
        });

        Assert.ThrowsAny<Exception>(() => Catalog(configuration));
    }

    [Fact]
    public async Task InvalidSnapshotConfigurationRejectsApplicationStartup()
    {
        await using var factory = new FinancialWebApplicationFactory(
            configurationOverrides: new Dictionary<string, string?>
            {
                ["Financial:Pricing:Snapshots:0:PricingId"] = "invalid"
            });

        var exception = Assert.Throws<InvalidOperationException>(() => factory.Services);
        Assert.Contains("PricingId", exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task RequiredButMissingSnapshotsRejectApplicationStartup()
    {
        await using var factory = new FinancialWebApplicationFactory(
            configurationOverrides: new Dictionary<string, string?>
            {
                ["Financial:Pricing:RequireSnapshots"] = "true",
                ["Financial:Pricing:Snapshots"] = null
            });

        var exception = Assert.Throws<InvalidOperationException>(() => factory.Services);
        Assert.Contains("Snapshots", exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task IncompleteExecutionEligibilityRejectsApplicationStartup()
    {
        await using var factory = new CheckedInPricingWebApplicationFactory();
        await using var configured = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Financial:Pricing:Snapshots:0:Authorization"] = "EstimationOnly"
                })));

        var exception = Assert.Throws<InvalidOperationException>(() => configured.Services);
        Assert.Contains("No complete execution-eligible pricing schedule", exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingRequiredCacheWriteRateRejectsApplicationStartup()
    {
        await using var factory = new CheckedInPricingWebApplicationFactory();
        await using var configured = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Financial:Pricing:Snapshots:0:CacheWritePrices:ThirtyMinutes"] = null
                })));

        var exception = Assert.Throws<InvalidOperationException>(() => configured.Services);
        Assert.Contains("ThirtyMinutes", exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingSnapshotFlagRemainsMandatory()
    {
        await using var factory = new CheckedInPricingWebApplicationFactory();
        await using var configured = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Financial:Pricing:RequireSnapshots"] = null
                })));

        _ = Assert.IsType<InMemoryModelPricingCatalog>(
            configured.Services.GetRequiredService<IModelPricingCatalog>());
    }

    [Fact]
    public async Task FalseSnapshotFlagCannotDisableValidation()
    {
        await using var factory = new CheckedInPricingWebApplicationFactory();
        await using var configured = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Financial:Pricing:RequireSnapshots"] = "false"
                })));

        var exception = Assert.Throws<InvalidOperationException>(() => configured.Services);
        Assert.Contains("RequireSnapshots", exception.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task EnvironmentCannotBypassMandatorySnapshots(string environment)
    {
        await using var factory = new CheckedInPricingWebApplicationFactory();
        await using var configured = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Financial:Pricing:RequireSnapshots"] = "false"
                }));
        });

        var exception = Assert.Throws<InvalidOperationException>(() => configured.Services);
        Assert.Contains("RequireSnapshots", exception.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not-a-boolean")]
    [InlineData("")]
    public async Task MalformedSnapshotFlagIsRejected(string value)
    {
        await using var factory = new CheckedInPricingWebApplicationFactory();
        await using var configured = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Financial:Pricing:RequireSnapshots"] = value
                })));

        var exception = Assert.Throws<InvalidOperationException>(() => configured.Services);
        Assert.Contains("RequireSnapshots", exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void DirectLegacyCatalogConstructionRemainsCompatible()
    {
        var legacy = FinancialTestData.CreatePricing();
        var catalog = new InMemoryModelPricingCatalog([legacy]);
        Assert.NotNull(catalog.Find(legacy.Provider, legacy.Model, legacy.ProcessingTier!, legacy.EffectiveFrom));
    }

    [Theory]
    [InlineData(0, "InputPricePerMillionTokens", "0.11")]
    [InlineData(0, "CachedInputPricePerMillionTokens", "0.02")]
    [InlineData(0, "CachedInputPricePerMillionTokens", "0")]
    [InlineData(0, "CacheWritePrices:ThirtyMinutes", "0.126")]
    [InlineData(0, "CacheWritePrices:ThirtyMinutes", "0")]
    [InlineData(0, "OutputPricePerMillionTokens", "0.51")]
    [InlineData(1, "InputPricePerMillionTokens", "0.21")]
    [InlineData(1, "CachedInputPricePerMillionTokens", "0.03")]
    [InlineData(1, "CachedInputPricePerMillionTokens", "0")]
    [InlineData(1, "CacheWritePrices:ThirtyMinutes", "0.26")]
    [InlineData(1, "CacheWritePrices:ThirtyMinutes", "0")]
    [InlineData(1, "OutputPricePerMillionTokens", "0.76")]
    public async Task ValidButUnapprovedRateRejectsActualApplicationStartup(int band, string field, string value)
    {
        var overrides = new Dictionary<string, string?>
        {
            [$"Financial:Pricing:Snapshots:{band}:{field}"] = value,
            ["Financial:Pricing:RequireSnapshots"] = null
        };
        if (band == 0 && !field.StartsWith("CacheWritePrices", StringComparison.Ordinal))
        {
            overrides[$"Financial:Pricing:Entries:0:{field}"] = value;
        }

        using var configuration = Configuration(overrides);
        var catalog = Catalog(configuration);
        Assert.Equal(PricingResolutionStatus.Found, catalog.Resolve(Query(band == 0 ? 0 : 272001)).Status);

        await using var factory = new CheckedInPricingWebApplicationFactory();
        await using var configured = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(overrides)));
        var exception = Assert.Throws<InvalidOperationException>(() => configured.Services);
        Assert.Contains("does not match the approved", exception.Message, StringComparison.Ordinal);
        Assert.Equal(0, factory.BlockedProviderRequestCount);
    }

    [Theory]
    [InlineData(false, "Development")]
    [InlineData(true, "Development")]
    [InlineData(false, "Production")]
    [InlineData(true, "Production")]
    public async Task ContiguousButUnapprovedBoundariesRejectActualApplicationStartup(bool changeMaximum, string environment)
    {
        var overrides = changeMaximum
            ? new Dictionary<string, string?>
            {
                ["Financial:Pricing:Snapshots:0:MaximumSupportedInputTokens"] = "921999",
                ["Financial:Pricing:Snapshots:1:MaximumSupportedInputTokens"] = "921999",
                ["Financial:Pricing:Snapshots:1:MaximumInputTokens"] = "921999"
            }
            : new Dictionary<string, string?>
            {
                ["Financial:Pricing:Snapshots:0:MaximumInputTokens"] = "272001",
                ["Financial:Pricing:Snapshots:1:MinimumInputTokens"] = "272002"
            };

        using var configuration = Configuration(overrides);
        var catalog = Catalog(configuration);
        Assert.Equal(PricingResolutionStatus.Found, catalog.Resolve(Query(272000)).Status);
        Assert.Equal(PricingResolutionStatus.Found, catalog.Resolve(Query(272002)).Status);

        await using var factory = new CheckedInPricingWebApplicationFactory();
        await using var configured = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(overrides));
        });
        var exception = Assert.Throws<InvalidOperationException>(() => configured.Services);
        Assert.Contains("does not match the approved", exception.Message, StringComparison.Ordinal);
        Assert.Equal(0, factory.BlockedProviderRequestCount);
    }

    [Fact]
    public async Task ValidShortOnlyScheduleRejectsActualApplicationStartup()
    {
        using var source = Configuration();
        var settings = source.AsEnumerable()
            .Where(item => item.Value is not null &&
                !item.Key.StartsWith("Financial:Pricing:Snapshots:1:", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(item => item.Key, item => item.Value, StringComparer.OrdinalIgnoreCase);
        settings["Financial:Pricing:Snapshots:0:MaximumSupportedInputTokens"] = "272000";
        settings["OpenAI:ApiKey"] = "synthetic-test-key";

        using var configuration = (ConfigurationRoot)new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var catalog = Catalog(configuration);
        Assert.Equal(PricingResolutionStatus.Found, catalog.Resolve(Query(272000)).Status);
        Assert.Equal(PricingResolutionStatus.Missing, catalog.Resolve(Query(272001)).Status);

        await using var factory = new CheckedInPricingWebApplicationFactory();
        await using var configured = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                configuration.Sources.Clear();
                configuration.AddInMemoryCollection(settings);
            }));
        var exception = Assert.Throws<InvalidOperationException>(() => configured.Services);
        Assert.Contains("does not match the approved", exception.Message, StringComparison.Ordinal);
        Assert.Equal(0, factory.BlockedProviderRequestCount);
    }

    [Fact]
    public void ApprovedPolicyDoesNotDependOnConfigurationOrder()
    {
        using var configuration = Configuration();
        var snapshots = ModelPricingConfiguration.LoadSnapshots(configuration);
        new ApprovedPricingScheduleValidator().Validate([snapshots[1], snapshots[0]]);
    }

    [Fact]
    public void ConcurrentReadsReturnTheSameSnapshot()
    {
        using var configuration = Configuration();
        var catalog = Catalog(configuration);
        var expected = catalog.Resolve(Query(272001)).Snapshot;
        var results = new ModelPricingResolution[256];

        Parallel.For(0, results.Length, i => results[i] = catalog.Resolve(Query(272001)));

        Assert.All(results, result =>
        {
            Assert.Equal(PricingResolutionStatus.Found, result.Status);
            Assert.Same(expected, result.Snapshot);
        });
    }
}
