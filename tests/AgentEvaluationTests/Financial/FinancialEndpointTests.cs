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

        var usage = RecordUsage(factory, executionId, CreateEndpointUsage(
            actualModel: FinancialWebApplicationFactory.TestModel));
        RecordFinancial(factory, CreateFinancialResult(usage, UsageCostStatus.Calculated, 0.0071m));

        var result = await client.GetFromJsonAsync<UsageCostAggregate>(GetCostUrl(executionId), ct);

        Assert.NotNull(result);
        Assert.Equal(1, result.TotalUniqueRequestCount);
        Assert.Equal(1, result.CalculatedRequestCount);
        Assert.Equal(0, result.UnknownRequestCount);
        Assert.True(result.CompleteFinancialExposureKnown);
        Assert.Equal(0.0071m, Assert.Single(result.CurrencyTotals).CalculatedSubtotal);
        Assert.Equal(0.0071m, Assert.Single(result.Records).TotalCost);

        var financialRecorder = factory.Services.GetRequiredService<IFinancialUsageRecorder>();
        var storedCount = financialRecorder.GetFinancialRecords().Count;
        var repeated = await client.GetFromJsonAsync<UsageCostAggregate>(GetCostUrl(executionId), ct);
        Assert.NotNull(repeated);
        Assert.Equal(result.TotalUniqueRequestCount, repeated.TotalUniqueRequestCount);
        Assert.Equal(result.CompleteFinancialExposureKnown, repeated.CompleteFinancialExposureKnown);
        Assert.Equal(result.CurrencyTotals.Single().CalculatedSubtotal,
            repeated.CurrencyTotals.Single().CalculatedSubtotal);
        Assert.Equal(storedCount, financialRecorder.GetFinancialRecords().Count);
    }

    [Fact]
    public async Task
        FIN_HTTP_002_EstimatedCostReturned()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new FinancialWebApplicationFactory();
        using var client = factory.CreateClient();
        var executionId = Guid.NewGuid();

        var usage = RecordUsage(factory, executionId, CreateEndpointUsage(
            actualModel: FinancialWebApplicationFactory.TestModel));
        RecordFinancial(factory, CreateFinancialResult(usage, UsageCostStatus.Estimated, 0.0075m));

        var result = await client.GetFromJsonAsync<UsageCostAggregate>(GetCostUrl(executionId), ct);

        Assert.NotNull(result);
        Assert.Equal(1, result.TotalUniqueRequestCount);
        Assert.Equal(1, result.EstimatedRequestCount);
        Assert.Equal(0, result.UnknownRequestCount);
        Assert.False(result.CompleteFinancialExposureKnown);
        Assert.Equal(0.0075m, Assert.Single(result.CurrencyTotals).EstimatedSubtotal);
        Assert.Equal(UsageCostStatus.Estimated, Assert.Single(result.Records).Status);
    }

    [Fact]
    public async Task
        FIN_HTTP_009_KnownZeroCostReturned()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new FinancialWebApplicationFactory();
        using var client = factory.CreateClient();
        var executionId = Guid.NewGuid();
        var usage = RecordUsage(factory, executionId, CreateEndpointUsage(
            actualModel: FinancialWebApplicationFactory.TestModel));
        RecordFinancial(factory, CreateFinancialResult(usage, UsageCostStatus.KnownZero, 0m));

        var result = await client.GetFromJsonAsync<UsageCostAggregate>(GetCostUrl(executionId), ct);

        Assert.NotNull(result);
        Assert.Equal(1, result.KnownZeroRequestCount);
        Assert.Equal(0m, Assert.Single(result.CurrencyTotals).CalculatedSubtotal);
        Assert.True(result.CompleteFinancialExposureKnown);
        Assert.Equal(UsageCostStatus.KnownZero, Assert.Single(result.Records).Status);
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

        var calculated = RecordUsage(factory, executionId, CreateEndpointUsage(
            actualModel: FinancialWebApplicationFactory.TestModel));
        var estimated = RecordUsage(factory, executionId, CreateEndpointUsage(
            actualModel: FinancialWebApplicationFactory.TestModel));
        RecordUsage(factory, executionId, CreateEndpointUsage(actualModel: "unknown-model"));
        RecordFinancial(factory, CreateFinancialResult(calculated, UsageCostStatus.Calculated, 0.0071m));
        RecordFinancial(factory, CreateFinancialResult(estimated, UsageCostStatus.Estimated, 0.0075m));

        var result = await client.GetFromJsonAsync<UsageCostAggregate>(GetCostUrl(executionId), ct);

        Assert.NotNull(result);
        Assert.Equal(3, result.TotalUniqueRequestCount);
        Assert.Equal(1, result.CalculatedRequestCount);
        Assert.Equal(1, result.EstimatedRequestCount);
        Assert.Equal(1, result.UnknownRequestCount);
        Assert.False(result.CompleteFinancialExposureKnown);
        Assert.Equal(3, result.Records.Count);
        var currency = Assert.Single(result.CurrencyTotals);
        Assert.Equal(0.0071m, currency.CalculatedSubtotal);
        Assert.Equal(0.0075m, currency.EstimatedSubtotal);
        Assert.Null(Assert.Single(result.Records, record => record.Status == UsageCostStatus.Unknown).TotalCost);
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

    private static TokenUsageRecord RecordUsage(
        FinancialWebApplicationFactory factory,
        Guid executionId,
        TokenUsageRecord usage)
    {
        var recorded = usage with
        {
            ExecutionId = executionId,
            Provider = "OpenAI",
            RequestedModel = FinancialWebApplicationFactory.TestModel,
            Currency = "USD",
            PricingRegion = "Global"
        };
        factory.Services.GetRequiredService<IUsageRecorder>().Record(recorded);
        return recorded;
    }

    private static void RecordFinancial(FinancialWebApplicationFactory factory, UsageCostRecord cost)
    {
        Assert.Equal(FinancialRecordDisposition.Added,
            factory.Services.GetRequiredService<IFinancialUsageRecorder>().RecordFinancial(cost));
    }

    private static TokenUsageRecord CreateEndpointUsage(string? actualModel) =>
        FinancialTestData.CreateUsage(
            input: 1000,
            output: 500,
            total: 1500,
            cached: 200,
            actualModel: actualModel,
            requestedModel: FinancialWebApplicationFactory.TestModel) with
        {
            InputTokens = 1000,
            OutputTokens = 500,
            TotalTokens = 1500,
            CachedInputTokens = 200,
            CacheWriteTokens = 0,
            MetadataEvidence = new BillingMetadataEvidence(
                new(1000, BillingEvidenceStatus.Available, BillingEvidenceSource.MicrosoftExtensionsAi),
                new(500, BillingEvidenceStatus.Available, BillingEvidenceSource.MicrosoftExtensionsAi),
                new(1500, BillingEvidenceStatus.Available, BillingEvidenceSource.MicrosoftExtensionsAi),
                new(200, BillingEvidenceStatus.Available, BillingEvidenceSource.MicrosoftExtensionsAi),
                new(0, BillingEvidenceStatus.Available, BillingEvidenceSource.VerifiedRawProviderResponse),
                null,
                BillingEvidenceStatus.Available,
                BillingEvidenceStatus.Unavailable,
                null,
                null,
                true,
                BillingEvidenceSource.MicrosoftExtensionsAi)
        };

    private static UsageCostRecord CreateFinancialResult(
        TokenUsageRecord usage,
        UsageCostStatus status,
        decimal amount) =>
        new(
            RequestId: usage.RequestId,
            ExecutionId: usage.ExecutionId,
            AssignmentId: usage.AssignmentId,
            AgentName: usage.AgentName,
            Provider: usage.Provider,
            Model: usage.ActualModel,
            PricingId: Guid.NewGuid(),
            Currency: usage.Currency,
            InputCost: amount,
            CachedInputCost: 0m,
            OutputCost: 0m,
            TotalCost: amount,
            Status: status,
            Reason: status == UsageCostStatus.Estimated ? "Synthetic estimate" : null,
            CalculatedAt: usage.CompletedAt,
            RequestedProcessingTier: usage.RequestedProcessingTier,
            ActualProcessingTier: usage.ActualProcessingTier,
            PricingProcessingTier: usage.ActualProcessingTier,
            RequestedModel: usage.RequestedModel,
            OrganizationIdentity: usage.OrganizationIdentity,
            EmployeeIdentity: usage.EmployeeIdentity,
            PricingRegion: usage.PricingRegion,
            BillingProfile: "StandardTextTokens",
            ProviderRequestId: usage.ProviderRequestId,
            ProviderCompletionId: usage.ProviderCompletionId,
            RequestOccurredAt: usage.StartedAt,
            CacheWriteCost: 0m,
            BillingEvidence: usage.MetadataEvidence)
        {
            CacheWriteRetentionTokens = usage.CacheWriteRetentionTokens
        };
}