using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AgentEvaluationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;
using Xunit;

namespace AgentEvaluationTests.Financial;

public sealed class FinancialEndpointTests
{
    [Fact]
    public async Task
        FIN_HTTP_001_CalculatedCostReturned()
    {
        var ct = TestContext.Current.CancellationToken;

        await using var factory =
            new FinancialWebApplicationFactory();

        using var client = factory.CreateClient();

        var executionId = Guid.NewGuid();

        RecordUsage(
            factory,
            executionId,
            FinancialTestData.CreateUsage(
                actualModel: FinancialWebApplicationFactory.TestModel));

        var result = await client
            .GetFromJsonAsync<UsageCostSummary>(
                GetCostUrl(executionId),
                ct);

        Assert.NotNull(result);

        Assert.Equal(
            executionId,
            result.ExecutionId);

        Assert.Equal(1, result.RequestCount);

        Assert.Equal(
            1,
            result.CalculatedRequestCount);

        Assert.Equal(
            0,
            result.EstimatedRequestCount);

        Assert.Equal(
            0,
            result.UnknownCostRequestCount);

        Assert.Equal(
            0.0071m,
            result.CalculatedSubtotal);

        Assert.Equal(
            0.0071m,
            result.ReportedCostSubtotal);

        Assert.Null(result.EstimatedSubtotal);

        Assert.True(result.AllRequestsPriced);

        Assert.True(result.AllRequestsCalculated);

        Assert.Equal("USD", result.Currency);

        var cost = Assert.Single(result.Costs);

        Assert.Equal(
            UsageCostStatus.Calculated,
            cost.Status);
        Assert.Equal(ProcessingTiers.Standard, cost.RequestedProcessingTier);
        Assert.Equal(ProcessingTiers.Standard, cost.ActualProcessingTier);
        Assert.Equal(ProcessingTiers.Standard, cost.PricingProcessingTier);

        using var response = await client.GetAsync(GetCostUrl(executionId), ct);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var serializedCost = Assert.Single(json.RootElement.GetProperty("costs").EnumerateArray());
        Assert.Equal("Standard", serializedCost.GetProperty("requestedProcessingTier").GetString());
        Assert.Equal("Standard", serializedCost.GetProperty("actualProcessingTier").GetString());
        Assert.Equal("Standard", serializedCost.GetProperty("pricingProcessingTier").GetString());
    }

    [Fact]
    public async Task
        FIN_HTTP_002_EstimatedCostReturned()
    {
        var ct = TestContext.Current.CancellationToken;

        await using var factory =
            new FinancialWebApplicationFactory();

        using var client = factory.CreateClient();

        var executionId = Guid.NewGuid();

        RecordUsage(
            factory,
            executionId,
            FinancialTestData.CreateUsage(
                cached: null,
                actualModel: FinancialWebApplicationFactory.TestModel));

        var result = await client
            .GetFromJsonAsync<UsageCostSummary>(
                GetCostUrl(executionId),
                ct);

        Assert.NotNull(result);

        Assert.Equal(1, result.RequestCount);

        Assert.Equal(
            0,
            result.CalculatedRequestCount);

        Assert.Equal(
            1,
            result.EstimatedRequestCount);

        Assert.Equal(
            0,
            result.UnknownCostRequestCount);

        Assert.Null(result.CalculatedSubtotal);

        Assert.Equal(
            0.0075m,
            result.EstimatedSubtotal);

        Assert.Equal(
            0.0075m,
            result.ReportedCostSubtotal);

        Assert.True(result.AllRequestsPriced);

        Assert.False(result.AllRequestsCalculated);

        Assert.Equal("USD", result.Currency);

        var cost = Assert.Single(result.Costs);

        Assert.Equal(
            UsageCostStatus.Estimated,
            cost.Status);

        Assert.NotNull(cost.Reason);
    }

    [Fact]
    public async Task
        FIN_HTTP_003_UnknownCostReturned()
    {
        var ct = TestContext.Current.CancellationToken;

        await using var factory =
            new FinancialWebApplicationFactory();

        using var client = factory.CreateClient();

        var executionId = Guid.NewGuid();

        RecordUsage(
            factory,
            executionId,
            FinancialTestData.CreateUsage(
                actualModel: "unknown-model"));

        var result = await client
            .GetFromJsonAsync<UsageCostSummary>(
                GetCostUrl(executionId),
                ct);

        Assert.NotNull(result);

        Assert.Equal(1, result.RequestCount);

        Assert.Equal(
            1,
            result.UnknownCostRequestCount);

        Assert.Equal(
            0,
            result.CalculatedRequestCount);

        Assert.Equal(
            0,
            result.EstimatedRequestCount);

        Assert.Null(result.CalculatedSubtotal);

        Assert.Null(result.EstimatedSubtotal);

        Assert.Null(result.ReportedCostSubtotal);

        Assert.Null(result.Currency);

        Assert.False(result.AllRequestsPriced);

        Assert.False(result.AllRequestsCalculated);

        var cost = Assert.Single(result.Costs);

        Assert.Equal(
            UsageCostStatus.MissingPricing,
            cost.Status);

        Assert.Null(cost.TotalCost);
    }

    [Fact]
    public async Task
        FIN_HTTP_004_MixedCostsReturned()
    {
        var ct = TestContext.Current.CancellationToken;

        await using var factory =
            new FinancialWebApplicationFactory();

        using var client = factory.CreateClient();

        var executionId = Guid.NewGuid();

        RecordUsage(
            factory,
            executionId,
            FinancialTestData.CreateUsage(
                actualModel: FinancialWebApplicationFactory.TestModel));

        RecordUsage(
            factory,
            executionId,
            FinancialTestData.CreateUsage(
                cached: null,
                actualModel: FinancialWebApplicationFactory.TestModel));

        RecordUsage(
            factory,
            executionId,
            FinancialTestData.CreateUsage(
                actualModel: "unknown-model"));

        var result = await client
            .GetFromJsonAsync<UsageCostSummary>(
                GetCostUrl(executionId),
                ct);

        Assert.NotNull(result);

        Assert.Equal(3, result.RequestCount);

        Assert.Equal(
            1,
            result.CalculatedRequestCount);

        Assert.Equal(
            1,
            result.EstimatedRequestCount);

        Assert.Equal(
            1,
            result.UnknownCostRequestCount);

        Assert.Equal(
            0.0071m,
            result.CalculatedSubtotal);

        Assert.Equal(
            0.0075m,
            result.EstimatedSubtotal);

        Assert.Equal(
            0.0146m,
            result.ReportedCostSubtotal);

        Assert.False(result.AllRequestsPriced);

        Assert.False(result.AllRequestsCalculated);

        Assert.Equal("USD", result.Currency);

        Assert.Equal(3, result.Costs.Count);
    }

    [Fact]
    public async Task
        FIN_HTTP_005_UnknownExecutionReturns404()
    {
        var ct = TestContext.Current.CancellationToken;

        await using var factory =
            new FinancialWebApplicationFactory();

        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            GetCostUrl(Guid.NewGuid()),
            ct);

        Assert.Equal(
            HttpStatusCode.NotFound,
            response.StatusCode);
    }

    [Fact]
    public async Task
        FIN_HTTP_006_EmptyExecutionReturns400()
    {
        var ct = TestContext.Current.CancellationToken;

        await using var factory =
            new FinancialWebApplicationFactory();

        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            GetCostUrl(Guid.Empty),
            ct);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);
    }

    [Fact]
    public async Task
        FIN_HTTP_007_CompleteCostTotalIsAbsent()
    {
        var ct = TestContext.Current.CancellationToken;

        await using var factory =
            new FinancialWebApplicationFactory();

        using var client = factory.CreateClient();

        var executionId = Guid.NewGuid();

        RecordUsage(
            factory,
            executionId,
            FinancialTestData.CreateUsage(
                actualModel: FinancialWebApplicationFactory.TestModel));

        using var response = await client.GetAsync(
            GetCostUrl(executionId),
            ct);

        response.EnsureSuccessStatusCode();

        await using var stream =
            await response.Content
                .ReadAsStreamAsync(ct);

        using var document =
            await JsonDocument.ParseAsync(
                stream,
                cancellationToken: ct);

        var root = document.RootElement;

        Assert.False(
            root.TryGetProperty(
                "completeCostTotal",
                out _));

        Assert.False(
            root.TryGetProperty(
                "CompleteCostTotal",
                out _));

        Assert.True(
            root.TryGetProperty(
                "reportedCostSubtotal",
                out var subtotal));

        Assert.Equal(
            0.0071m,
            subtotal.GetDecimal());

        Assert.True(
            root.TryGetProperty(
                "allRequestsCalculated",
                out var calculated));

        Assert.True(calculated.GetBoolean());
    }

    [Fact]
    public async Task
        FIN_HTTP_008_EndpointUnavailableInProduction()
    {
        var ct = TestContext.Current.CancellationToken;

        await using var factory =
            new FinancialWebApplicationFactory(
                environment: "Production");

        using var client = factory.CreateClient();

        var executionId = Guid.NewGuid();

        // Seed a valid record so that a 404 cannot
        // simply mean the execution was not found.
        RecordUsage(
            factory,
            executionId,
            FinancialTestData.CreateUsage(
                actualModel: FinancialWebApplicationFactory.TestModel));

        using var response = await client.GetAsync(
            GetCostUrl(executionId),
            ct);

        Assert.Equal(
            HttpStatusCode.NotFound,
            response.StatusCode);
    }

    private static string GetCostUrl(
        Guid executionId)
    {
        return $"/test/usage/{executionId}/cost";
    }

    private static void RecordUsage(
        FinancialWebApplicationFactory factory,
        Guid executionId,
        TokenUsageRecord usage)
    {
        var recorder = factory.Services
            .GetRequiredService<IUsageRecorder>();

        recorder.Record(
            usage with
            {
                ExecutionId = executionId,
                Provider = "OpenAI",
                RequestedModel =
                    FinancialWebApplicationFactory
                        .TestModel
            });
    }
}