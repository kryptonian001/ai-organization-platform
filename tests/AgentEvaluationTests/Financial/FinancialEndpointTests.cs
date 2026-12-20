using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AgentEvaluationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Organization.Application.Interfaces.Financial;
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
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);
        var executionId = Guid.NewGuid();

        var usage = RecordUsage(factory, executionId, CreateEndpointUsage(
            actualModel: FinancialWebApplicationFactory.TestModel));
        RecordFinancial(factory, CreateFinancialResult(factory, usage, UsageCostStatus.Calculated, 0.0071m));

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
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);
        var executionId = Guid.NewGuid();

        var usage = RecordUsage(factory, executionId, CreateEndpointUsage(
            actualModel: FinancialWebApplicationFactory.TestModel));
        RecordFinancial(factory, CreateFinancialResult(factory, usage, UsageCostStatus.Estimated, 0.0075m));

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
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);
        var executionId = Guid.NewGuid();
        var usage = RecordUsage(factory, executionId, CreateEndpointUsage(
            actualModel: FinancialWebApplicationFactory.TestModel, input: 0, output: 0, cached: 0));
        RecordFinancial(factory, CreateFinancialResult(factory, usage, UsageCostStatus.KnownZero, 0m));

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
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);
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
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);
        var executionId = Guid.NewGuid();

        var calculated = RecordUsage(factory, executionId, CreateEndpointUsage(
            actualModel: FinancialWebApplicationFactory.TestModel));
        var estimated = RecordUsage(factory, executionId, CreateEndpointUsage(
            actualModel: FinancialWebApplicationFactory.TestModel));
        RecordUsage(factory, executionId, CreateEndpointUsage(actualModel: "unknown-model"));
        RecordFinancial(factory, CreateFinancialResult(factory, calculated, UsageCostStatus.Calculated, 0.0071m));
        RecordFinancial(factory, CreateFinancialResult(factory, estimated, UsageCostStatus.Estimated, 0.0075m));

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

        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);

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

        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);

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
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);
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

        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);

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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task R3_SRC_006_CrossExecutionDuplicateUsageIsInvalid(bool requestedExecutionFirst)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new FinancialWebApplicationFactory();
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);
        var executionA = Guid.NewGuid();
        var executionB = Guid.NewGuid();
        var template = CreateEndpointUsage(actualModel: FinancialWebApplicationFactory.TestModel);
        TokenUsageRecord selected;
        if (requestedExecutionFirst)
        {
            selected = RecordUsage(factory, executionA, template);
            RecordUsage(factory, executionB, template);
        }
        else
        {
            RecordUsage(factory, executionB, template);
            selected = RecordUsage(factory, executionA, template);
        }
        var cost = CreateFinancialResult(factory, selected, UsageCostStatus.Calculated, 0.0071m);
        Assert.Equal(UsageCostStatus.Calculated, cost.Status);
        RecordFinancial(factory, cost);

        using var response = await client.GetAsync(GetCostUrl(executionA), ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<UsageCostAggregate>(ct);

        Assert.NotNull(result);
        Assert.Equal(1, result.TotalUniqueRequestCount);
        Assert.Equal(1, result.InvalidRequestCount);
        Assert.Equal(0, result.CalculatedRequestCount);
        Assert.Equal(0, result.KnownZeroRequestCount);
        Assert.Equal(0, result.EstimatedRequestCount);
        var record = Assert.Single(result.Records);
        Assert.Equal(UsageCostStatus.InvalidUsage, record.Status);
        Assert.Equal(executionA, record.ExecutionId);
        Assert.Null(record.InputCost);
        Assert.Null(record.CachedInputCost);
        Assert.Null(record.CacheWriteCost);
        Assert.Null(record.OutputCost);
        Assert.Null(record.TotalCost);
        var currency = Assert.Single(result.CurrencyTotals);
        Assert.Null(currency.CalculatedSubtotal);
        Assert.Null(currency.EstimatedSubtotal);
        Assert.False(result.CompleteFinancialExposureKnown);
    }

    [Fact]
    public async Task R3_SRC_006_UnknownExecutionReturns404WithUnrelatedUsage()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new FinancialWebApplicationFactory();
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);
        RecordUsage(factory, Guid.NewGuid(), CreateEndpointUsage(actualModel: FinancialWebApplicationFactory.TestModel));

        using var response = await client.GetAsync(GetCostUrl(Guid.NewGuid()), ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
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

    private static TokenUsageRecord CreateEndpointUsage(
        string? actualModel,
        long input = 1000,
        long output = 500,
        long cached = 200) =>
        FinancialTestData.CreateUsage(
            input: input,
            output: output,
            total: input + output,
            cached: cached,
            actualModel: actualModel,
            requestedModel: FinancialWebApplicationFactory.TestModel) with
        {
            InputTokens = input,
            OutputTokens = output,
            TotalTokens = input + output,
            CachedInputTokens = cached,
            CacheWriteTokens = 0,
            MetadataEvidence = new BillingMetadataEvidence(
                new(input, BillingEvidenceStatus.Available, BillingEvidenceSource.MicrosoftExtensionsAi),
                new(output, BillingEvidenceStatus.Available, BillingEvidenceSource.MicrosoftExtensionsAi),
                new(input + output, BillingEvidenceStatus.Available, BillingEvidenceSource.MicrosoftExtensionsAi),
                new(cached, BillingEvidenceStatus.Available, BillingEvidenceSource.MicrosoftExtensionsAi),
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
        FinancialWebApplicationFactory factory,
        TokenUsageRecord usage,
        UsageCostStatus status,
        decimal amount)
    {
        if (status is UsageCostStatus.Calculated or UsageCostStatus.KnownZero)
        {
            return factory.Services.GetRequiredService<IActualUsageCostCalculator>()
                .Calculate(usage, usage.CompletedAt);
        }

        return new UsageCostRecord(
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

    [Fact]
    public async Task R3_032_FabricatedRecordedFinancialResultCannotContributeToEndpointSubtotal()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new FinancialWebApplicationFactory();
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);
        var executionId = Guid.NewGuid();
        var usage = RecordUsage(factory, executionId, CreateEndpointUsage(
            actualModel: FinancialWebApplicationFactory.TestModel));
        var calculator = factory.Services.GetRequiredService<IActualUsageCostCalculator>();
        var authentic = calculator.Calculate(usage, usage.CompletedAt);
        var fabricated = authentic with
        {
            InputCost = authentic.InputCost + 0.001m,
            TotalCost = authentic.TotalCost + 0.001m
        };
        RecordFinancial(factory, fabricated);

        var result = await client.GetFromJsonAsync<UsageCostAggregate>(GetCostUrl(executionId), ct);

        Assert.NotNull(result);
        Assert.Equal(0, result.CalculatedRequestCount);
        Assert.Equal(1, result.InvalidRequestCount);
        Assert.False(result.CompleteFinancialExposureKnown);
        Assert.Null(Assert.Single(result.CurrencyTotals).CalculatedSubtotal);
        Assert.Null(Assert.Single(result.Records).TotalCost);
    }
}