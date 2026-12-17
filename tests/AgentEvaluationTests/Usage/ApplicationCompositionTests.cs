using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Financial;
using Organization.Infrastructure.Financial;
using Xunit;

namespace AgentEvaluationTests.Usage;

public sealed class ApplicationCompositionTests
{
    private static WebApplicationFactory<Program> CreateFactory(
        string? model = "gpt-6-luna", string? apiKey = "test-key",
        ExternalProviderRequestGuard? requestGuard = null)
    {
        var settings = SyntheticIntegrationTestHost
            .CreateSettings(model, apiKey);

        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
                SyntheticIntegrationTestHost.Configure(
                    builder,
                    "Production",
                    settings,
                    requestGuard));
    }

    [Theory]
    [InlineData("CTO")]
    [InlineData("SRE")]
    [InlineData("SoftwareEngineer")]
    [InlineData("QAEngineer")]
    public async Task USGH_001_RoleClientIsTracked(string role)
    {
        await using var factory = CreateFactory();

        var client = factory.Services
            .GetRequiredKeyedService<IChatClient>(role);

        Assert.IsType<UsageTrackingChatClient>(client);
    }

    [Fact]
    public async Task FIN_CFG_009_ProductionCatalogLoadsConfiguredPricing()
    {
        await using var factory = CreateFactory();

        var catalog = factory.Services
            .GetRequiredService<IModelPricingCatalog>();

        Assert.IsType<InMemoryModelPricingCatalog>(catalog);
        var price = catalog.Find(
            "OpenAI",
            "gpt-6-luna",
            ProcessingTiers.Standard,
            DateTimeOffset.UtcNow);

        Assert.NotNull(price);
        Assert.Equal("USD", price.Currency);
        Assert.Null(catalog.Find(
            "OpenAI",
            "gpt-4o-mini",
            ProcessingTiers.Standard,
            DateTimeOffset.UtcNow));
        Assert.Null(catalog.Find(
            "OpenAI", "test-model", ProcessingTiers.Standard, DateTimeOffset.UtcNow));
        Assert.Null(catalog.Find(
            "OpenAI", "gpt-6-luna", ProcessingTiers.Fast, DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task USGH_007_ExternalProviderRequestsAreBlocked()
    {
        using var requestGuard = new ExternalProviderRequestGuard();
        await using var factory = CreateFactory(requestGuard: requestGuard);
        var client = factory.Services
            .GetRequiredKeyedService<IChatClient>("CTO");

        var exception = await Record.ExceptionAsync(async () =>
        {
            await client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "guard verification")],
                cancellationToken: TestContext.Current.CancellationToken);
        });

        Assert.NotNull(exception);
        Assert.True(ContainsProviderRequestBlock(exception));
        Assert.Same(requestGuard, factory.Services.GetRequiredService<ExternalProviderRequestGuard>());
        Assert.True(requestGuard.RequestCount > 0);
        var record = Assert.Single(
            factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Equal(ProcessingTiers.Standard, record.RequestedProcessingTier);
        Assert.Null(record.ActualProcessingTier);
    }

    [Fact]
    public async Task USGH_002_NoRawDefaultClientExists()
    {
        await using var factory = CreateFactory();
        var services = factory.Services;

        Assert.Null(services.GetService<IChatClient>());
        Assert.Throws<InvalidOperationException>(
            () => services.GetRequiredService<IChatClient>());
    }

    [Theory]
    [InlineData("UnauthorizedRole")]
    [InlineData("writer")]
    public async Task USGH_003_UnknownRoleCannotResolveClient(string role)
    {
        await using var factory = CreateFactory();

        Assert.Throws<InvalidOperationException>(
            () => factory.Services
                .GetRequiredKeyedService<IChatClient>(role));
    }

    [Theory]
    [InlineData("CTO")]
    [InlineData("SRE")]
    [InlineData("SoftwareEngineer")]
    [InlineData("QAEngineer")]
    public async Task USGH_004_EachRoleHasOneClientRegistration(string role)
    {
        await using var factory = CreateFactory();

        var clients = factory.Services.GetKeyedServices<IChatClient>(role);

        Assert.IsType<UsageTrackingChatClient>(Assert.Single(clients));
    }

    [Fact]
    public async Task USGH_005_ContextUsesSameInstance()
    {
        await using var factory = CreateFactory().WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IUsageExecutionContext>();
                services.AddSingleton<IUsageExecutionContext>(sp =>
                    sp.GetRequiredService<UsageExecutionContext>());
            }));
        var services = factory.Services;

        var concrete = services.GetRequiredService<UsageExecutionContext>();
        var abstraction = services.GetRequiredService<IUsageExecutionContext>();
        Assert.Same(concrete, abstraction);
        var executionId = Guid.NewGuid();
        var assignmentId = Guid.NewGuid();

        using (concrete.BeginScope(executionId, assignmentId))
        {
            Assert.Equal(
                new UsageExecutionContextSnapshot(executionId, assignmentId),
                abstraction.GetCurrentSnapshot());
        }
    }

    [Theory]
    [InlineData(null, "test-key", "OpenAI:Model")]
    [InlineData("test-model", null, "OpenAI:ApiKey")]
    [InlineData("gpt-6-luna", null, "OpenAI:ApiKey")]
    public async Task USGH_006_MissingConfigurationFailsStartup(
        string? model, string? apiKey, string missingKey)
    {
        await using var factory = CreateFactory(model, apiKey);

        var exception = Assert.Throws<InvalidOperationException>(
            () => factory.Services);

        Assert.Equal($"Missing configuration: {missingKey}", exception.Message);
    }

    private static bool ContainsProviderRequestBlock(
        Exception exception)
    {
        if (exception is ExternalProviderRequestBlockedException)
        {
            return true;
        }

        if (exception is AggregateException aggregate)
        {
            return aggregate.InnerExceptions
                .Any(ContainsProviderRequestBlock);
        }

        return exception.InnerException is not null &&
               ContainsProviderRequestBlock(exception.InnerException);
    }
}