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
        await using var factory = new FinancialWebApplicationFactory();
        using var client = factory.CreateClient();
        var executionId = Guid.NewGuid();

        RecordUsage(factory, executionId, FinancialTestData.CreateUsage(
            actualModel: FinancialWebApplicationFactory.TestModel));

        var result = await client.GetFromJsonAsync<UsageCostAggregate>(GetCostUrl(executionId), ct);

        Assert.NotNull(result);
        Assert.Equal(1, result.TotalUniqueRequestCount);
        Assert.Equal(0, result.CalculatedRequestCount);
        Assert.Equal(1, result.UnknownRequestCount);
        Assert.False(result.CompleteFinancialExposureKnown);
        Assert.Null(Assert.Single(result.Records).TotalCost);
    }

    [Fact]
    public async Task
        FIN_HTTP_002_EstimatedCostReturned()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new FinancialWebApplicationFactory();
        using var client = factory.CreateClient();
        var executionId = Guid.NewGuid();

        RecordUsage(factory, executionId, FinancialTestData.CreateUsage(
            cached: null,
            actualModel: FinancialWebApplicationFactory.TestModel));

        var result = await client.GetFromJsonAsync<UsageCostAggregate>(GetCostUrl(executionId), ct);

        Assert.NotNull(result);
        Assert.Equal(1, result.UnknownRequestCount);
        Assert.Equal(0, result.EstimatedRequestCount);
        Assert.False(result.CompleteFinancialExposureKnown);
        Assert.Null(Assert.Single(result.Records).TotalCost);
    }

    [Fact]
    public async Task
        FIN_HTTP_003_UnknownCostReturned()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new FinancialWebApplicationFactory();
        using var client = factory.CreateClient();
        var executionId = Guid.NewGuid();

        RecordUsage(factory, executionId, FinancialTestData.CreateUsage(actualModel: "unknown-model"));

        var result = await client.GetFromJsonAsync<UsageCostAggregate>(GetCostUrl(executionId), ct);

        Assert.NotNull(result);
        Assert.Equal(1, result.TotalUniqueRequestCount);
        Assert.Equal(1, result.UnknownRequestCount);
        Assert.False(result.CompleteFinancialExposureKnown);
        Assert.Null(Assert.Single(result.Records).TotalCost);
    }

    [Fact]
    public async Task
        FIN_HTTP_004_MixedCostsReturned()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new FinancialWebApplicationFactory();
        using var client = factory.CreateClient();
        var executionId = Guid.NewGuid();

        RecordUsage(factory, executionId, FinancialTestData.CreateUsage(
            actualModel: FinancialWebApplicationFactory.TestModel));
        RecordUsage(factory, executionId, FinancialTestData.CreateUsage(
            cached: null,
            actualModel: FinancialWebApplicationFactory.TestModel));
        RecordUsage(factory, executionId, FinancialTestData.CreateUsage(actualModel: "unknown-model"));

        var result = await client.GetFromJsonAsync<UsageCostAggregate>(GetCostUrl(executionId), ct);

        Assert.NotNull(result);
        Assert.Equal(3, result.TotalUniqueRequestCount);
        Assert.Equal(3, result.UnknownRequestCount);
        Assert.False(result.CompleteFinancialExposureKnown);
        Assert.Equal(3, result.Records.Count);
        Assert.All(result.Records, record => Assert.Null(record.TotalCost));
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
        await using var factory = new FinancialWebApplicationFactory();
        using var client = factory.CreateClient();
        var executionId = Guid.NewGuid();
        RecordUsage(factory, executionId, FinancialTestData.CreateUsage(
            actualModel: FinancialWebApplicationFactory.TestModel));

        using var response = await client.GetAsync(GetCostUrl(executionId), ct);
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = document.RootElement;

        Assert.False(root.TryGetProperty("completeCostTotal", out _));
        Assert.False(root.TryGetProperty("CompleteCostTotal", out _));
        Assert.True(root.TryGetProperty("completeFinancialExposureKnown", out var complete));
        Assert.False(complete.GetBoolean());
        Assert.Equal(1, root.GetProperty("unknownRequestCount").GetInt32());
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