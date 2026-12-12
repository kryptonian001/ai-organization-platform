using AgentEvaluationTests.Infrastructure;
using Agents.WebAPI.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Organization.Application.Interfaces.Financial;
using Organization.Contracts.Financial;
using Organization.Infrastructure.Financial;

namespace AgentEvaluationTests.Financial;

public sealed class SyntheticPricingScheduleValidatorTests
{
    private const string SnapshotPrefix = "Financial:Pricing:Snapshots:0:";
    private static readonly SyntheticPricingScheduleValidator Validator = new("gpt-6-luna");

    private static ModelPricingSnapshot Snapshot(string? field = null, string? value = null)
    {
        var settings = SyntheticIntegrationTestHost.CreateSettings();
        if (field is not null)
        {
            if (value is null)
                settings.Remove(SnapshotPrefix + field);
            else
                settings[SnapshotPrefix + field] = value;
        }

        using var configuration = (ConfigurationRoot)new ConfigurationBuilder()
            .AddInMemoryCollection(settings).Build();
        return Assert.Single(ModelPricingConfiguration.LoadSnapshots(configuration));
    }

    [Fact]
    public void SYN_PRC_001_CompleteApprovedScheduleIsAccepted()
    {
        Validator.Validate([Snapshot()]);
    }

    [Fact]
    public void SYN_PRC_002_EmptyScheduleIsRejected()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => Validator.Validate([]));
        Assert.Contains("Exactly one synthetic pricing band", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SYN_PRC_003_AdditionalBandIsRejected()
    {
        var snapshot = Snapshot();
        var exception = Assert.Throws<InvalidOperationException>(() => Validator.Validate([snapshot, snapshot]));
        Assert.Contains("Exactly one synthetic pricing band", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("InputPricePerMillionTokens", "2.51")]
    [InlineData("CachedInputPricePerMillionTokens", "0.51")]
    [InlineData("CachedInputPricePerMillionTokens", null)]
    [InlineData("CacheWritePrices:ThirtyMinutes", "1.26")]
    [InlineData("OutputPricePerMillionTokens", "10.01")]
    [InlineData("MaximumInputTokens", "271999")]
    [InlineData("MinimumInputTokens", "1")]
    [InlineData("MaximumSupportedInputTokens", "272001")]
    [InlineData("Provider", "OtherProvider")]
    [InlineData("Model", "other-model")]
    [InlineData("ProcessingTier", "Fast")]
    [InlineData("Region", "OtherRegion")]
    [InlineData("Currency", "EUR")]
    [InlineData("Authorization", "EstimationOnly")]
    [InlineData("RegionEligibility", "Unsupported")]
    [InlineData("CacheWritePrices:ThirtyMinutes", null)]
    public void SYN_PRC_004_Through_015_UnapprovedSnapshotIsRejected(string field, string? value)
    {
        var snapshot = Snapshot(field, value);
        var exception = Assert.Throws<InvalidOperationException>(() => Validator.Validate([snapshot]));
        Assert.Contains("approved synthetic pricing policy", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SYN_PRC_016_ValidSyntheticApplicationStarts()
    {
        using var guard = new ExternalProviderRequestGuard();
        await using var factory = new FinancialWebApplicationFactory { RequestGuard = guard };

        Assert.IsType<SyntheticPricingScheduleValidator>(
            factory.Services.GetRequiredService<IApprovedPricingScheduleValidator>());
        var catalog = factory.Services.GetRequiredService<IModelPricingCatalog>();
        var result = catalog.Resolve(new ModelPricingQuery("OpenAI", "gpt-6-luna", "Standard",
            "Global", "USD", 272000, DateTimeOffset.UtcNow, PricingPurpose.Execution));
        Assert.Equal(PricingResolutionStatus.Found, result.Status);
        Assert.Equal(1.25m, result.Snapshot!.FindCacheWritePrice(CacheWriteRetention.ThirtyMinutes).PricePerMillionTokens);
        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task SYN_PRC_017_AlteredSyntheticPricingRejectsApplicationStartup()
    {
        var overrides = new Dictionary<string, string?>
        {
            [SnapshotPrefix + "CacheWritePrices:ThirtyMinutes"] = "1.26"
        };
        var settings = SyntheticIntegrationTestHost.CreateSettings();
        settings[SnapshotPrefix + "CacheWritePrices:ThirtyMinutes"] = "1.26";
        using var configuration = (ConfigurationRoot)new ConfigurationBuilder()
            .AddInMemoryCollection(settings).Build();
        var catalog = new InMemoryModelPricingCatalog(
            ModelPricingConfiguration.Load(configuration), ModelPricingConfiguration.LoadSnapshots(configuration));
        var query = new ModelPricingQuery("OpenAI", "gpt-6-luna", "Standard",
            "Global", "USD", 0, DateTimeOffset.UtcNow, PricingPurpose.Execution);
        Assert.Equal(PricingResolutionStatus.Found, catalog.Resolve(query).Status);

        using var guard = new ExternalProviderRequestGuard();
        await using var factory = new FinancialWebApplicationFactory(configurationOverrides: overrides)
        {
            RequestGuard = guard
        };
        var exception = Assert.Throws<InvalidOperationException>(() => factory.Services);
        Assert.Contains("approved synthetic pricing policy", exception.Message, StringComparison.Ordinal);
        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task SYN_PRC_018_NormalApplicationUsesProductionValidator()
    {
        await using var factory = new CheckedInPricingWebApplicationFactory();
        var validators = factory.Services.GetServices<IApprovedPricingScheduleValidator>();
        Assert.IsType<ApprovedPricingScheduleValidator>(Assert.Single(validators));
        Assert.IsType<InMemoryModelPricingCatalog>(factory.Services.GetRequiredService<IModelPricingCatalog>());
        Assert.Equal(0, factory.BlockedProviderRequestCount);
    }
}
