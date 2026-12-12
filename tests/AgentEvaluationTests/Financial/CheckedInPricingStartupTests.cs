using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Middleware;
using Agents.WebAPI.Configuration;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Organization.Application.Interfaces.Financial;
using Organization.Contracts.Financial;
using Xunit;

namespace AgentEvaluationTests.Financial;

public sealed class CheckedInPricingStartupTests
{
    private const string ExpectedModel = "gpt-6-luna";

    private const string ApprovalReference =
        "FIN-CATALOG-003-APPROVAL-001";

    [Fact]
    public async Task
        FIN_CLOSE_009_ApplicationStartsWithoutPricingOverrides()
    {
        // Arrange
        await using var factory =
            new CheckedInPricingWebApplicationFactory();

        // Act
        var services = factory.Services;

        var settings =
            services.GetRequiredService<OpenAIRuntimeSettings>();

        var catalog =
            services.GetRequiredService<IModelPricingCatalog>();

        var pricing = catalog.Find(
            "OpenAI",
            settings.Model,
            settings.ProcessingTier,
            DateTimeOffset.UtcNow);

        // Assert
        Assert.Equal(
            ExpectedModel,
            settings.Model);

        Assert.Equal(
            ProcessingTiers.Standard,
            settings.ProcessingTier);

        Assert.NotNull(pricing);

        Assert.Equal(
            Guid.Parse(
                "65ed2e8c-2a81-48d3-82b8-1598e3d811e1"),
            pricing.PricingId);

        Assert.Equal(
            ApprovalReference,
            pricing.ApprovalReference);

        Assert.Equal(
            ProcessingTiers.Standard,
            pricing.ProcessingTier);

        Assert.True(
            pricing.RequiresAdditionalBillingReconciliation);

        Assert.Equal(
            0,
            factory.BlockedProviderRequestCount);
    }

    [Theory]
    [InlineData("CTO")]
    [InlineData("SRE")]
    [InlineData("SoftwareEngineer")]
    [InlineData("QAEngineer")]
    public async Task FIN_CLOSE_010_EmployeeClientsResolve(
        string employeeRole)
    {
        // Arrange
        await using var factory =
            new CheckedInPricingWebApplicationFactory();

        // Act
        var client =
            factory.Services
                .GetRequiredKeyedService<IChatClient>(
                    employeeRole);

        // Assert
        Assert.IsType<UsageTrackingChatClient>(client);

        Assert.Equal(
            0,
            factory.BlockedProviderRequestCount);
    }

    [Fact]
    public async Task
        FIN_CLOSE_011_ProviderRequestsAreRejected()
    {
        // Arrange
        await using var factory =
            new CheckedInPricingWebApplicationFactory
            {
                UseSyntheticInputTokenBoundCalculator = true
            };

        Assert.Equal(
            0,
            factory.BlockedProviderRequestCount);

        // Act
        var exception = await SendSyntheticRequest(factory);

        // Assert
        Assert.NotNull(exception);

        Assert.Contains(
            "Outbound provider HTTP requests are disabled",
            exception.ToString());

        Assert.True(
            factory.BlockedProviderRequestCount > 0,
            "The request must reach the rejecting transport.");
    }

    [Fact]
    public async Task UnverifiedInputBoundRejectsBeforeTerminalTransport()
    {
        await using var factory = new CheckedInPricingWebApplicationFactory();

        var exception = await SendSyntheticRequest(factory);

        Assert.NotNull(exception);
        Assert.Contains("A verified input-token bound is unavailable.", exception.ToString());
        Assert.Equal(0, factory.BlockedProviderRequestCount);
    }

    private static async Task<Exception?> SendSyntheticRequest(
        CheckedInPricingWebApplicationFactory factory)
    {
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("CTO");
        return await Record.ExceptionAsync(async () =>
        {
            await client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "Synthetic transport rejection test.")],
                cancellationToken: TestContext.Current.CancellationToken);
        });
    }
}