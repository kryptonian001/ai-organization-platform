using AgentEvaluationTests.Infrastructure;
using Agents.WebAPI.Configuration;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Organization.Contracts.Financial;
using Organization.Infrastructure.Financial;
using Xunit;

namespace AgentEvaluationTests.Usage;

public sealed class OpenAIRuntimeAuthorizationTests
{
    private static IConfiguration Configuration(string? model, string? tier, string? apiKey = "test-key") =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["OpenAI:Model"] = model,
            ["OpenAI:ProcessingTier"] = tier,
            ["OpenAI:ApiKey"] = apiKey
        }).Build();

    [Fact]
    public void AuthorizedSettingsAreLoadedUnchanged()
    {
        var settings = OpenAIRuntimeSettings.Load(Configuration("gpt-6-luna", "Standard"));

        Assert.Equal("gpt-6-luna", settings.Model);
        Assert.Equal(ProcessingTiers.Standard, settings.ProcessingTier);
        Assert.Equal("test-key", settings.ApiKey);
    }

    [Theory]
    [InlineData("gpt-4o")]
    [InlineData("GPT-6-LUNA")]
    [InlineData("gpt-6-luna ")]
    [InlineData(" gpt-6-luna")]
    public void OtherModelValuesAreRejected(string model)
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => OpenAIRuntimeSettings.Load(Configuration(model, "Standard")));

        Assert.Equal("Only the OpenAI model 'gpt-6-luna' is authorized.", exception.Message);
    }

    [Theory]
    [InlineData("Fast")]
    [InlineData("standard")]
    [InlineData("Standard ")]
    [InlineData("unknown")]
    public void OtherRequestedTiersAreRejected(string tier)
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => OpenAIRuntimeSettings.Load(Configuration("gpt-6-luna", tier)));

        Assert.Equal("Only Standard OpenAI processing is authorized.", exception.Message);
    }

    [Theory]
    [InlineData(null, "Standard", "test-key", "OpenAI:Model")]
    [InlineData(" ", "Standard", "test-key", "OpenAI:Model")]
    [InlineData("gpt-6-luna", null, "test-key", "OpenAI:ProcessingTier")]
    [InlineData("gpt-6-luna", " ", "test-key", "OpenAI:ProcessingTier")]
    [InlineData("gpt-6-luna", "Standard", null, "OpenAI:ApiKey")]
    public void MissingSettingsAreRejected(string? model, string? tier, string? apiKey, string key)
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => OpenAIRuntimeSettings.Load(Configuration(model, tier, apiKey)));

        Assert.Equal($"Missing configuration: {key}", exception.Message);
    }

    [Theory]
    [InlineData("gpt-4o", "Standard", "Only the OpenAI model 'gpt-6-luna' is authorized.")]
    [InlineData("gpt-6-luna", "Fast", "Only Standard OpenAI processing is authorized.")]
    public async Task PricedUnauthorizedOverridesFailActualApplicationStartup(
        string model, string tier, string expectedMessage)
    {
        var settings = SyntheticIntegrationTestHost.CreateSettings(model);
        settings["OpenAI:ProcessingTier"] = tier;
        settings[SyntheticIntegrationTestHost.PricingPrefix + "ProcessingTier"] = tier;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var catalog = new InMemoryModelPricingCatalog(ModelPricingConfiguration.Load(configuration));
        Assert.NotNull(catalog.Find("OpenAI", model, tier, DateTimeOffset.UtcNow));

        using var requestGuard = new ExternalProviderRequestGuard();
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => SyntheticIntegrationTestHost.Configure(builder, "Production", settings, requestGuard));

        var exception = Assert.Throws<InvalidOperationException>(() => factory.Services);
        Assert.Equal(expectedMessage, exception.Message);
        Assert.Equal(0, requestGuard.RequestCount);
    }
}
