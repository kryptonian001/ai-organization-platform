using Agents.WebAPI.Configuration;
using Microsoft.Extensions.Configuration;
using Organization.Contracts.Financial;
using Organization.Infrastructure.Financial;
using System.Globalization;
using Xunit;

namespace AgentEvaluationTests.Financial;

public sealed class CheckedInPricingConfigurationTests
{
    private const string Model = "gpt-6-luna";

    private const string ApprovalReference =
        "FIN-CATALOG-003-APPROVAL-001";

    private static ConfigurationRoot LoadConfiguration()
    {
        return (ConfigurationRoot)new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile(
                "Configuration/CheckedInAppSettings.json",
                optional: false,
                reloadOnChange: false)
            .Build();
    }

    [Fact]
    public void FIN_CLOSE_001_CheckedInConfigurationLoads()
    {
        // Arrange
        using var configuration = LoadConfiguration();

        // Act
        var entries =
            ModelPricingConfiguration.Load(configuration);

        var catalog =
            new InMemoryModelPricingCatalog(entries);

        // Assert
        Assert.Equal(2, entries.Count);

        foreach (var entry in entries)
        {
            var resolved = catalog.Find(
                entry.Provider,
                entry.Model,
                entry.ProcessingTier!,
                entry.EffectiveFrom);

            Assert.NotNull(resolved);

            Assert.Equal(
                entry.PricingId,
                resolved.PricingId);
        }
    }

    [Theory]
    [InlineData(
        "Standard",
        "65ed2e8c-2a81-48d3-82b8-1598e3d811e1",
        "0.10",
        "0.01",
        "0.50")]
    [InlineData(
        "Fast",
        "4af914ba-e551-489a-87e8-ccfb40bcba32",
        "0.20",
        "0.02",
        "1.00")]
    public void FIN_CLOSE_002_ApprovedRatesArePreserved(
        string tier,
        string pricingId,
        string inputRate,
        string cachedRate,
        string outputRate)
    {
        // Arrange
        using var configuration = LoadConfiguration();

        // Act
        var entries =
            ModelPricingConfiguration.Load(configuration);

        var pricing = Assert.Single(
            entries.Where(x => x.ProcessingTier == tier));

        // Assert
        Assert.Equal(
            Guid.Parse(pricingId),
            pricing.PricingId);

        Assert.Equal("OpenAI", pricing.Provider);
        Assert.Equal(Model, pricing.Model);
        Assert.Equal("USD", pricing.Currency);

        Assert.Equal(
            ParseDecimal(inputRate),
            pricing.InputPricePerMillionTokens);

        Assert.Equal(
            ParseDecimal(cachedRate),
            pricing.CachedInputPricePerMillionTokens);

        Assert.Equal(
            ParseDecimal(outputRate),
            pricing.OutputPricePerMillionTokens);
    }

    [Fact]
    public void FIN_CLOSE_003_ApprovalMetadataIsComplete()
    {
        // Arrange
        using var configuration = LoadConfiguration();

        // Act
        var entries =
            ModelPricingConfiguration.Load(configuration);

        // Assert
        Assert.All(entries, entry =>
        {
            Assert.Equal(
                "OWNER-0001",
                entry.ApprovedBy);

            Assert.Equal(
                ApprovalReference,
                entry.ApprovalReference);

            Assert.NotNull(entry.VerifiedAt);
            Assert.NotNull(entry.ApprovedAt);

            Assert.True(
                entry.VerifiedAt!.Value <=
                entry.ApprovedAt!.Value);

            Assert.True(
                entry.ApprovedAt.Value <=
                entry.EffectiveFrom);
        });
    }

    [Fact]
    public void FIN_CLOSE_004_ProviderEffectiveDateRemainsUnknown()
    {
        // Arrange
        using var configuration = LoadConfiguration();

        // Act
        var entries =
            ModelPricingConfiguration.Load(configuration);

        // Assert
        Assert.All(
            entries,
            entry => Assert.Null(
                entry.ProviderEffectiveFrom));
    }

    [Fact]
    public void FIN_CLOSE_005_BillingLimitationsArePreserved()
    {
        // Arrange
        using var configuration = LoadConfiguration();

        // Act
        var entries =
            ModelPricingConfiguration.Load(configuration);

        // Assert
        Assert.All(entries, entry =>
        {
            Assert.Equal(
                272000L,
                entry.MaximumSupportedInputTokens);

            Assert.Equal(
                "StandardTextTokens",
                entry.BillingProfile);

            Assert.True(
                entry.RequiresAdditionalBillingReconciliation);
        });
    }

    [Fact]
    public void FIN_CLOSE_006_DefaultModelAndTierAreCorrect()
    {
        // Arrange
        using var configuration = LoadConfiguration();

        // Assert
        Assert.Equal(
            Model,
            configuration["OpenAI:Model"]);

        Assert.Equal(
            ProcessingTiers.Standard,
            configuration["OpenAI:ProcessingTier"]);
    }

    [Fact]
    public void FIN_CLOSE_007_NoDeprecatedModelPricingRemains()
    {
        // Arrange
        using var configuration = LoadConfiguration();

        // Act
        var entries =
            ModelPricingConfiguration.Load(configuration);

        // Assert
        Assert.All(
            entries,
            entry => Assert.Equal(
                Model,
                entry.Model));
    }

    [Fact]
    public void FIN_CLOSE_008_PricingIsNotEffectiveBeforeApproval()
    {
        // Arrange
        using var configuration = LoadConfiguration();

        var entries =
            ModelPricingConfiguration.Load(configuration);

        var catalog =
            new InMemoryModelPricingCatalog(entries);

        // Act and Assert
        foreach (var entry in entries)
        {
            var result = catalog.Find(
                entry.Provider,
                entry.Model,
                entry.ProcessingTier!,
                entry.ApprovedAt!.Value.AddTicks(-1));

            Assert.Null(result);
        }
    }

    private static decimal ParseDecimal(string value)
    {
        return decimal.Parse(
            value,
            CultureInfo.InvariantCulture);
    }
}