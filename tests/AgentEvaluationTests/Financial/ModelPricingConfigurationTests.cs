using Agents.WebAPI.Configuration;
using Microsoft.Extensions.Configuration;
using Organization.Infrastructure.Financial;
using Xunit;

namespace AgentEvaluationTests.Financial;

public sealed class ModelPricingConfigurationTests
{
    internal const string Prefix =
        "Financial:Pricing:Entries:0:";

    internal static Dictionary<string, string?>
        CreateValidSettings()
    {
        return new Dictionary<string, string?>
        {
            [Prefix + "PricingId"] =
                "ba0bfe20-cc6a-46dd-8a13-b20ac9879fc5",

            [Prefix + "Provider"] = "Mock",
            [Prefix + "Model"] = "test-model",
            [Prefix + "Currency"] = "USD",

            [Prefix + "InputPricePerMillionTokens"] =
                "2.50",

            [Prefix + "CachedInputPricePerMillionTokens"] =
                "0.50",

            [Prefix + "OutputPricePerMillionTokens"] =
                "10.00",

            [Prefix + "EffectiveFrom"] =
                "2026-01-01T00:00:00Z",

            [Prefix + "VerifiedAt"] =
                "2026-01-01T00:00:00Z",

            [Prefix + "BillingProfile"] =
                "StandardTextTokens",
            [Prefix + "ProcessingTier"] = "Standard",
            [Prefix + "ApprovedBy"] = "Synthetic approver",
            [Prefix + "ApprovedAt"] = "2026-01-01T00:00:00Z",
            [Prefix + "ApprovalReference"] = "Synthetic approval",
            [Prefix + "RequiresAdditionalBillingReconciliation"] = "false",

            [Prefix + "SourceReference"] =
                "https://example.invalid/test-pricing"
        };
    }

    private static IConfiguration BuildConfiguration(
        Dictionary<string, string?> settings)
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();
    }

    [Fact]
    public void FIN_CFG_001_LoadsValidPricing()
    {
        var configuration = BuildConfiguration(
            CreateValidSettings());

        var result = ModelPricingConfiguration
            .Load(configuration);

        var price = Assert.Single(result);

        Assert.Equal("test-model", price.Model);
        Assert.Equal(2.50m,
            price.InputPricePerMillionTokens);
        Assert.Equal(0.50m,
            price.CachedInputPricePerMillionTokens);
        Assert.Equal(10m,
            price.OutputPricePerMillionTokens);

        Assert.NotNull(price.VerifiedAt);
    }

    [Fact]
    public void FIN_CFG_002_EmptyCatalogRejected()
    {
        var configuration =
            BuildConfiguration(new());

        Assert.Throws<InvalidOperationException>(
            () => ModelPricingConfiguration
                .Load(configuration));
    }

    [Theory]
    [InlineData("PricingId")]
    [InlineData("Provider")]
    [InlineData("Model")]
    [InlineData("Currency")]
    [InlineData("InputPricePerMillionTokens")]
    [InlineData("OutputPricePerMillionTokens")]
    [InlineData("EffectiveFrom")]
    [InlineData("VerifiedAt")]
    [InlineData("BillingProfile")]
    [InlineData("SourceReference")]
    [InlineData("ProcessingTier")]
    [InlineData("ApprovedBy")]
    [InlineData("ApprovedAt")]
    [InlineData("ApprovalReference")]
    [InlineData("RequiresAdditionalBillingReconciliation")]
    public void FIN_CFG_003_RequiredPropertyRejected(
        string property)
    {
        var settings = CreateValidSettings();

        settings.Remove(Prefix + property);

        Assert.Throws<InvalidOperationException>(
            () => ModelPricingConfiguration.Load(
                BuildConfiguration(settings)));
    }

    [Theory]
    [InlineData("PricingId", "not-a-guid")]
    [InlineData("Currency", "EUR")]
    [InlineData("BillingProfile", "Unsupported")]
    [InlineData("SourceReference", "http://example.com")]
    [InlineData("InputPricePerMillionTokens", "invalid")]
    [InlineData("OutputPricePerMillionTokens", "invalid")]
    [InlineData("CachedInputPricePerMillionTokens", "invalid")]
    [InlineData("EffectiveFrom", "invalid")]
    [InlineData("VerifiedAt", "invalid")]
    [InlineData("EffectiveFrom", "2026-01-01T00:00:00")]
    public void FIN_CFG_004_InvalidPropertyRejected(
        string property,
        string value)
    {
        var settings = CreateValidSettings();

        settings[Prefix + property] = value;

        Assert.Throws<InvalidOperationException>(
            () => ModelPricingConfiguration.Load(
                BuildConfiguration(settings)));
    }

    [Fact]
    public void FIN_CFG_005_ExplicitZeroPreserved()
    {
        var settings = CreateValidSettings();

        settings[
            Prefix + "InputPricePerMillionTokens"] = "0";

        settings[
            Prefix + "CachedInputPricePerMillionTokens"] = "0";

        settings[
            Prefix + "OutputPricePerMillionTokens"] = "0";

        var price = Assert.Single(
            ModelPricingConfiguration.Load(
                BuildConfiguration(settings)));

        Assert.Equal(0m,
            price.InputPricePerMillionTokens);

        Assert.Equal(0m,
            price.OutputPricePerMillionTokens);
    }

    [Fact]
    public void FIN_CFG_006_MissingCachedRatePreserved()
    {
        var settings = CreateValidSettings();

        settings.Remove(
            Prefix + "CachedInputPricePerMillionTokens");

        var price = Assert.Single(
            ModelPricingConfiguration.Load(
                BuildConfiguration(settings)));

        Assert.Null(
            price.CachedInputPricePerMillionTokens);
    }

    [Fact]
    public void FIN_CFG_007_NegativeRateRejectedByCatalog()
    {
        var settings = CreateValidSettings();

        settings[
            Prefix + "InputPricePerMillionTokens"] = "-1";

        var prices = ModelPricingConfiguration.Load(
            BuildConfiguration(settings));

        Assert.Throws<ArgumentException>(
            () => new InMemoryModelPricingCatalog(
                prices));
    }

    [Fact]
    public void FIN_CFG_008_DuplicateDefinitionRejected()
    {
        var settings = CreateValidSettings();

        foreach (var entry in settings.ToArray())
        {
            settings[
                entry.Key.Replace(
                    ":Entries:0:",
                    ":Entries:1:")] = entry.Value;
        }

        var prices = ModelPricingConfiguration.Load(
            BuildConfiguration(settings));

        Assert.Throws<ArgumentException>(
            () => new InMemoryModelPricingCatalog(
                prices));
    }
}