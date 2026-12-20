using AgentEvaluationTests.Financial.PricingMetadata;
using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Hosting;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using Organization.Application.Exceptions;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Usage;
using Organization.Application.Services.Financial;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;
using Organization.Infrastructure.Usage;
using Xunit;

namespace AgentEvaluationTests.Financial;

public sealed class ActualFinancialApplicationTests
{
    private static WebApplicationFactory<Program> CreateFactory(
        SyntheticOpenAIBillingTransport transport,
        string environment = "Production",
        bool rejectLegacyCalculator = false,
        decimal organizationLimit = 10000m,
        decimal employeeAllocation = 2500m,
        long maximumInputTokens = 1024)
    {
        var settings = SyntheticIntegrationTestHost.CreateSettings();
        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment(environment);
                builder.ConfigureAppConfiguration((_, configuration) =>
                {
                    configuration.Sources.Clear();
                    configuration.AddInMemoryCollection(settings);
                });
                builder.ConfigureTestServices(services =>
                {
                    SyntheticIntegrationTestHost.RegisterSyntheticPricingScheduleValidator(services);
                    SyntheticIntegrationTestHost.RegisterSyntheticFinancialAuthority(
                        services,
                        settings,
                        organizationLimit,
                        employeeAllocation);
                    SyntheticIntegrationTestHost.RegisterSyntheticExecutionContext(services);
                    services.RemoveAll<HttpMessageHandler>();
                    services.AddSingleton<HttpMessageHandler>(transport);
                    SyntheticIntegrationTestHost.RegisterTerminalHandler(services, transport);
                    SyntheticIntegrationTestHost.RegisterSyntheticInputTokenBoundCalculator(
                        services,
                        maximumInputTokens);
                    if (rejectLegacyCalculator)
                    {
                        services.RemoveAll<IUsageCostCalculator>();
                        services.AddSingleton<IUsageCostCalculator, ThrowingLegacyCalculator>();
                    }
                });
            });
    }

    [Fact]
    public async Task COST_101_ActualApplicationCompositionSharesFinancialRecorderAndCalculator()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        await using var factory = CreateFactory(transport);

        var actualCalculator = factory.Services.GetRequiredService<IActualUsageCostCalculator>();
        var usageRecorder = factory.Services.GetRequiredService<IUsageRecorder>();
        var financialRecorder = factory.Services.GetRequiredService<IFinancialUsageRecorder>();

        Assert.IsType<ActualUsageCostCalculator>(actualCalculator);
        Assert.Same(usageRecorder, financialRecorder);
        Assert.Equal(0, transport.SendCount);
    }

    [Fact]
    public async Task MissingSettlementAuthorityFailsStartupWithoutTransmission()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        await using var baseFactory = CreateFactory(transport);
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.RemoveAll<ITrustedBudgetSettlementService>()));
        Assert.Throws<InvalidOperationException>(() => factory.Services);
        Assert.Equal(0, transport.SendCount);
    }

    [Fact]
    public async Task FailedUsageRecordingRetainsRealDispatchedReservation()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueJson(OpenAIBillingResponseFixtures.CompleteUsageFixture());
        var recorder = new Mock<IUsageRecorder>();
        recorder.Setup(x => x.Record(It.IsAny<TokenUsageRecord>())).Throws(new InvalidOperationException("synthetic usage failure"));
        await using var baseFactory = CreateFactory(transport);
        await using var factory = baseFactory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IUsageRecorder>();
            services.AddSingleton(recorder.Object);
        }));
        await Assert.ThrowsAsync<UsageRecordingException>(() => factory.Services.GetRequiredKeyedService<IChatClient>("CTO")
            .GetResponseAsync([new ChatMessage(ChatRole.User, "Synthetic usage recording failure")],
                cancellationToken: TestContext.Current.CancellationToken));
        var period = BudgetPeriod.FromUtc(factory.Services.GetRequiredService<TimeProvider>().GetUtcNow());
        var account = factory.Services.GetRequiredService<IBudgetReservationStore>()
            .GetSnapshot("synthetic-organization", "synthetic-employee-cto", period);
        var reservation = Assert.Single(account.Reservations);
        Assert.Equal(BudgetReservationStatus.Unresolved, reservation.Status);
        Assert.True(reservation.CurrentOutstanding > 0);
        Assert.Null(reservation.AcceptedActual);
        Assert.Equal(1, transport.SendCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KeyedApplicationClientPreservesUnresolvedOriginalRequestExposure(bool streaming)
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        if (streaming)
            transport.EnqueueSse(OpenAIBillingResponseFixtures.StreamingFixture(), "req_settlement_stream");
        else
            transport.EnqueueJson(OpenAIBillingResponseFixtures.CompleteUsageFixture(), requestId: "req_settlement");
        await using var factory = CreateFactory(transport);
        var execution = Guid.NewGuid();
        var assignment = Guid.NewGuid();
        using (factory.Services.GetRequiredService<UsageExecutionContext>().BeginScope(execution, assignment))
        {
            var client = factory.Services.GetRequiredKeyedService<IChatClient>("CTO");
            if (streaming)
            {
                await foreach (var _ in client.GetStreamingResponseAsync(
                    [new ChatMessage(ChatRole.User, "Synthetic settlement")], cancellationToken: TestContext.Current.CancellationToken)) { }
            }
            else
            {
                await client.GetResponseAsync([new ChatMessage(ChatRole.User, "Synthetic settlement")],
                    cancellationToken: TestContext.Current.CancellationToken);
            }
        }
        var usage = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        var reservation = factory.Services.GetRequiredService<IBudgetReservationStore>().FindByRequestId(usage.RequestId);
        Assert.NotNull(reservation);
        Assert.Equal(BudgetReservationStatus.Unresolved, reservation.Status);
        Assert.True(reservation.CurrentOutstanding > 0);
        Assert.Equal(execution, reservation.Correlation.ExecutionId);
        Assert.Equal(assignment, reservation.Correlation.AssignmentId);
        Assert.Equal("CTO", reservation.Correlation.RegisteredAgentKey);
        Assert.Equal("synthetic-employee-cto", usage.EmployeeIdentity);
        Assert.Equal(usage.EmployeeIdentity, reservation.Correlation.EmployeeId);
        Assert.Equal(usage.OrganizationIdentity, reservation.Correlation.OrganizationId);
        Assert.Equal(streaming, usage.IsStreaming);
        Assert.Equal(1, transport.SendCount);
    }

    [Theory]
    [InlineData("CTO")]
    [InlineData("SRE")]
    [InlineData("SoftwareEngineer")]
    [InlineData("QAEngineer")]
    public async Task COST_102_Through_COST_105_RegisteredEmployeeCallsRecordFinancialAttribution(string role)
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueJson(OpenAIBillingResponseFixtures.CompleteUsageFixture(), requestId: "req_financial_role");
        await using var factory = CreateFactory(transport);
        var executionId = Guid.NewGuid();
        var assignmentId = Guid.NewGuid();
        var context = factory.Services.GetRequiredService<UsageExecutionContext>();

        using (context.BeginScope(executionId, assignmentId))
        {
            await factory.Services.GetRequiredKeyedService<IChatClient>(role).GetResponseAsync(
                [new ChatMessage(ChatRole.User, "Synthetic financial attribution")],
                cancellationToken: TestContext.Current.CancellationToken);
        }

        var usage = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        var financial = Assert.Single(factory.Services.GetRequiredService<IFinancialUsageRecorder>().GetFinancialRecords());
        Assert.Equal(1, transport.SendCount);
        Assert.Equal(usage.RequestId, financial.RequestId);
        Assert.Equal(role, usage.AgentName);
        Assert.Equal(SyntheticIntegrationTestHost.ExpectedEmployee(role), financial.EmployeeIdentity);
        Assert.Equal(financial.EmployeeIdentity, usage.EmployeeIdentity);
        Assert.Equal(executionId, financial.ExecutionId);
        Assert.Equal(assignmentId, financial.AssignmentId);
        Assert.Equal(UsageCostStatus.UnsupportedBillingEvidence, financial.Status);
        Assert.Null(financial.TotalCost);
    }

    [Fact]
    public async Task ActualKeyedClientsShareOrganizationAndEmployeeReservationCapacity()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        foreach (var role in new[] { "CTO", "SRE", "SoftwareEngineer", "QAEngineer" })
            transport.EnqueueJson(SyntheticOpenAIResponses.Completion(), requestId: $"req_shared_{role}");

        await using var factory = CreateFactory(
            transport,
            organizationLimit: 0.124m,
            employeeAllocation: 0.031m);
        var observed = ObserveCommittedReservationsAtTerminal(factory, transport);
        var services = factory.Services;
        var context = services.GetRequiredService<UsageExecutionContext>();
        var executionId = Guid.NewGuid();
        var assignmentId = Guid.NewGuid();

        using (context.BeginScope(executionId, assignmentId))
        {
            foreach (var role in new[] { "CTO", "SRE", "SoftwareEngineer", "QAEngineer" })
            {
                await services.GetRequiredKeyedService<IChatClient>(role).GetResponseAsync(
                    [new ChatMessage(ChatRole.User, $"Synthetic shared budget {role}")],
                    cancellationToken: TestContext.Current.CancellationToken);
            }
        }

        Assert.Equal(4, transport.SendCount);
        Assert.Equal(4, observed.Count);
        Assert.Equal(4, observed.Select(reservation => reservation.Correlation.RequestId).Distinct().Count());
        var period = BudgetPeriod.FromUtc(services.GetRequiredService<TimeProvider>().GetUtcNow());
        var store = services.GetRequiredService<IBudgetReservationStore>();
        var organization = store.GetSnapshot("synthetic-organization", "synthetic-employee-cto", period);
        Assert.Equal(0.12288m, organization.OrganizationExposure.CurrentOutstanding);
        Assert.Equal(0.00112m, organization.OrganizationAvailable);

        foreach (var role in new[] { "CTO", "SRE", "SoftwareEngineer", "QAEngineer" })
        {
            var employee = SyntheticIntegrationTestHost.ExpectedEmployee(role);
            var account = store.GetSnapshot("synthetic-organization", employee, period);
            Assert.Equal(0.03072m, account.EmployeeExposure.CurrentOutstanding);
            Assert.Equal(0.00028m, account.EmployeeAvailable);
            Assert.Contains(account.Reservations, reservation =>
                reservation.Correlation.RegisteredAgentKey == role &&
                reservation.Correlation.ExecutionId == executionId &&
                reservation.Correlation.AssignmentId == assignmentId);
        }

        await Assert.ThrowsAsync<ProviderRequestRejectedException>(() =>
            services.GetRequiredKeyedService<IChatClient>("CTO").GetResponseAsync(
                [new ChatMessage(ChatRole.User, "Synthetic repeated employee request")],
                cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(4, transport.SendCount);
        Assert.Equal(0.12288m,
            store.GetSnapshot("synthetic-organization", "synthetic-employee-cto", period)
                .OrganizationExposure.CurrentOutstanding);
    }

    [Fact]
    public async Task COST_106_MafToolLoopRecordsOneUnknownFinancialResultPerProviderCall()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueJson(SyntheticOpenAIResponses.ToolCall(), requestId: "req_financial_tool_1");
        transport.EnqueueJson(SyntheticOpenAIResponses.Completion(), requestId: "req_financial_tool_2");
        await using var factory = CreateFactory(transport);
        var observed = ObserveCommittedReservationsAtTerminal(factory, transport);
        var calls = 0;
        var tool = AIFunctionFactory.Create(() =>
        {
            calls++;
            return "Synthetic tool result";
        }, "synthetic_tool");
        var agent = new ChatClientAgent(
            factory.Services.GetRequiredKeyedService<IChatClient>("CTO"),
            new ChatClientAgentOptions
            {
                Name = "CTO",
                ChatOptions = new ChatOptions { Tools = [tool] }
            });
        var executionId = Guid.NewGuid();
        var assignmentId = Guid.NewGuid();
        var context = factory.Services.GetRequiredService<UsageExecutionContext>();

        using (context.BeginScope(executionId, assignmentId))
        {
            await agent.RunAsync("Use the synthetic tool", cancellationToken: TestContext.Current.CancellationToken);
        }

        var usage = factory.Services.GetRequiredService<IUsageRecorder>().GetRecords();
        var financial = factory.Services.GetRequiredService<IFinancialUsageRecorder>().GetFinancialRecords();
        Assert.Equal(1, calls);
        Assert.Equal(2, transport.SendCount);
        Assert.Equal(2, usage.Count);
        Assert.Equal(2, financial.Count);
        Assert.Equal(2, financial.Select(record => record.RequestId).Distinct().Count());
        Assert.Equal(2, observed.Count);
        Assert.Equal(2, observed.Select(reservation => reservation.Correlation.RequestId).Distinct().Count());
        var store = factory.Services.GetRequiredService<IBudgetReservationStore>();
        foreach (var record in usage)
        {
            var reservation = store.FindByRequestId(record.RequestId);
            Assert.NotNull(reservation);
            Assert.Equal(record.ExecutionId, reservation.Correlation.ExecutionId);
            Assert.Equal(record.AssignmentId, reservation.Correlation.AssignmentId);
            Assert.Equal(record.EmployeeIdentity, reservation.Correlation.EmployeeId);
            Assert.NotNull(reservation.AuthorizationConsumption);
            Assert.NotNull(reservation.DispatchAuthorizedAtUtc);
            Assert.Contains(observed, terminalReservation =>
                terminalReservation.Correlation.RequestId == record.RequestId);
        }
        Assert.All(financial, record =>
        {
            Assert.Equal("CTO", record.AgentName);
            Assert.Equal("synthetic-employee-cto", record.EmployeeIdentity);
            Assert.Equal(executionId, record.ExecutionId);
            Assert.Equal(assignmentId, record.AssignmentId);
            Assert.Null(record.TotalCost);
            Assert.Equal(UsageCostStatus.UnsupportedBillingEvidence, record.Status);
        });
    }

    private static List<BudgetReservationSnapshot> ObserveCommittedReservationsAtTerminal(
        WebApplicationFactory<Program> factory,
        SyntheticOpenAIBillingTransport transport)
    {
        var observed = new List<BudgetReservationSnapshot>();
        var observedRequestIds = new HashSet<Guid>();
        var services = factory.Services;
        var store = services.GetRequiredService<IBudgetReservationStore>();
        var period = BudgetPeriod.FromUtc(services.GetRequiredService<TimeProvider>().GetUtcNow());
        var employees = new[] { "CTO", "SRE", "SoftwareEngineer", "QAEngineer" }
            .Select(SyntheticIntegrationTestHost.ExpectedEmployee)
            .ToArray();
        transport.SetBeforeSend((_, _) =>
        {
            var newlyDispatched = employees
                .SelectMany(employee => store.GetSnapshot(
                    "synthetic-organization",
                    employee,
                    period).Reservations)
                .Where(reservation =>
                    !observedRequestIds.Contains(reservation.Correlation.RequestId) &&
                    reservation.DispatchAuthorizedAtUtc is not null)
                .ToArray();
            var reservation = Assert.Single(newlyDispatched);
            Assert.Equal(BudgetReservationStatus.Dispatched, reservation.Status);
            Assert.NotNull(reservation.AuthorizationConsumption);
            Assert.NotNull(reservation.DispatchAuthorizedAtUtc);
            Assert.True(reservation.CurrentOutstanding > 0m);
            Assert.Equal(
                SyntheticIntegrationTestHost.ExpectedEmployee(reservation.Correlation.RegisteredAgentKey),
                reservation.Correlation.EmployeeId);
            Assert.NotEqual(Guid.Empty, reservation.Correlation.ExecutionId);
            observedRequestIds.Add(reservation.Correlation.RequestId);
            observed.Add(reservation);
        });
        return observed;
    }

    [Fact]
    public async Task COST_058_DevelopmentEndpointCannotUseLegacyContextFreeCostCalculator()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        await using var factory = CreateFactory(transport, "Development", rejectLegacyCalculator: true);
        var executionId = Guid.NewGuid();
        var requestId = Guid.NewGuid();
        factory.Services.GetRequiredService<IUsageRecorder>().Record(new TokenUsageRecord(
            requestId, executionId, null, "CTO", "OpenAI", "requested-model", "reported-model",
            100, 10, 110, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
            TimeSpan.Zero, UsageExecutionStatus.Completed, null, false,
            "Standard", "Standard", null, null, null, null,
            BillingMetadataEvidence.Unknown(BillingEvidenceSource.MicrosoftExtensionsAi), "CTO",
            "Global", "USD"));

        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);
        using var response = await client.GetAsync(
            $"/test/usage/{executionId}/cost",
            TestContext.Current.CancellationToken);
        var result = await response.Content.ReadFromJsonAsync<UsageCostAggregate>(
            TestContext.Current.CancellationToken);

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(result);
        Assert.Equal(1, result.TotalUniqueRequestCount);
        Assert.Equal(1, result.UnknownRequestCount);
        Assert.False(result.CompleteFinancialExposureKnown);
        Assert.Null(Assert.Single(result.Records).TotalCost);
        Assert.Equal(0, transport.SendCount);
    }

    [Fact]
    public async Task COST_113_FinancialRecordingFailureIsExplicitAfterSuccessfulProviderCall()
    {
        var inner = new Mock<IChatClient>(MockBehavior.Strict);
        inner.Setup(client => client.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Synthetic success")));
        inner.Setup(client => client.Dispose());
        var financialRecorder = new Mock<IFinancialUsageRecorder>(MockBehavior.Strict);
        financialRecorder.Setup(recorder => recorder.RecordFinancial(It.IsAny<UsageCostRecord>()))
            .Throws(new InvalidOperationException("Synthetic financial store failure"));
        var calculator = new Mock<IActualUsageCostCalculator>(MockBehavior.Strict);
        calculator.Setup(value => value.Calculate(It.IsAny<TokenUsageRecord>(), It.IsAny<DateTimeOffset>()))
            .Returns((TokenUsageRecord usage, DateTimeOffset calculatedAt) => CreateUnknownCost(usage, calculatedAt));
        var usageRecorder = new InMemoryUsageRecorder();
        using var client = new UsageTrackingChatClient(
            inner.Object, usageRecorder, new UsageExecutionContext(), "CTO", "OpenAI", "test-model",
            actualCostCalculator: calculator.Object, financialRecorder: financialRecorder.Object);

        var exception = await Assert.ThrowsAsync<UsageRecordingException>(() => client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic request")],
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("financial result could not be recorded", exception.Message, StringComparison.Ordinal);
        Assert.Single(usageRecorder.GetRecords());
        financialRecorder.Verify(recorder => recorder.RecordFinancial(It.IsAny<UsageCostRecord>()), Times.Once);
    }

    [Fact]
    public async Task COST_R1_MismatchedFinancialIdentityLeavesUsageUnresolved()
    {
        var inner = new Mock<IChatClient>(MockBehavior.Strict);
        inner.Setup(client => client.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Synthetic success")));
        inner.Setup(client => client.Dispose());
        var calculator = new Mock<IActualUsageCostCalculator>(MockBehavior.Strict);
        calculator.Setup(value => value.Calculate(It.IsAny<TokenUsageRecord>(), It.IsAny<DateTimeOffset>()))
            .Returns((TokenUsageRecord usage, DateTimeOffset calculatedAt) =>
                CreateUnknownCost(usage, calculatedAt) with { RequestId = Guid.NewGuid() });
        var financialRecorder = new Mock<IFinancialUsageRecorder>(MockBehavior.Strict);
        var usageRecorder = new InMemoryUsageRecorder();
        using var client = new UsageTrackingChatClient(
            inner.Object, usageRecorder, new UsageExecutionContext(), "CTO", "OpenAI", "test-model",
            actualCostCalculator: calculator.Object, financialRecorder: financialRecorder.Object);

        await Assert.ThrowsAsync<UsageRecordingException>(() => client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic request")],
            cancellationToken: TestContext.Current.CancellationToken));

        var usage = Assert.Single(usageRecorder.GetRecords());
        financialRecorder.Verify(recorder => recorder.RecordFinancial(It.IsAny<UsageCostRecord>()), Times.Never);
        var aggregate = new UsageCostAggregator(calculator.Object).Aggregate(
            new UsageCostAggregationQuery(), usageRecorder.GetRecords(), usageRecorder.GetFinancialRecords());
        Assert.Equal(usage.RequestId, Assert.Single(aggregate.Records).RequestId);
        Assert.Equal(1, aggregate.UnknownRequestCount);
        Assert.False(aggregate.CompleteFinancialExposureKnown);
    }

    [Fact]
    public async Task COST_R1_ProviderCancellationRemainsPrimaryWhenFinancialWriteFails()
    {
        var cancellation = new OperationCanceledException("Synthetic provider cancellation");
        var inner = new Mock<IChatClient>(MockBehavior.Strict);
        inner.Setup(client => client.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(cancellation);
        inner.Setup(client => client.Dispose());
        var calculator = new Mock<IActualUsageCostCalculator>(MockBehavior.Strict);
        calculator.Setup(value => value.Calculate(It.IsAny<TokenUsageRecord>(), It.IsAny<DateTimeOffset>()))
            .Returns((TokenUsageRecord usage, DateTimeOffset calculatedAt) => CreateUnknownCost(usage, calculatedAt));
        var financialRecorder = new Mock<IFinancialUsageRecorder>(MockBehavior.Strict);
        financialRecorder.Setup(recorder => recorder.RecordFinancial(It.IsAny<UsageCostRecord>()))
            .Throws(new InvalidOperationException("Synthetic financial store failure"));
        var usageRecorder = new InMemoryUsageRecorder();
        using var client = new UsageTrackingChatClient(
            inner.Object, usageRecorder, new UsageExecutionContext(), "CTO", "OpenAI", "test-model",
            actualCostCalculator: calculator.Object, financialRecorder: financialRecorder.Object);

        var exception = await Assert.ThrowsAsync<OperationCanceledException>(() => client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic request")],
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Same(cancellation, exception);
        Assert.Equal(UsageExecutionStatus.Cancelled, Assert.Single(usageRecorder.GetRecords()).Status);
        financialRecorder.Verify(recorder => recorder.RecordFinancial(It.IsAny<UsageCostRecord>()), Times.Once);
    }

    [Fact]
    public async Task COST_113_FinancialCalculationFailureIsExplicitAfterSuccessfulProviderCall()
    {
        var inner = new Mock<IChatClient>(MockBehavior.Strict);
        inner.Setup(client => client.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Synthetic success")));
        inner.Setup(client => client.Dispose());
        var calculator = new Mock<IActualUsageCostCalculator>(MockBehavior.Strict);
        calculator.Setup(value => value.Calculate(It.IsAny<TokenUsageRecord>(), It.IsAny<DateTimeOffset>()))
            .Throws(new InvalidOperationException("Synthetic calculation failure"));
        var financialRecorder = new Mock<IFinancialUsageRecorder>(MockBehavior.Strict);
        var usageRecorder = new InMemoryUsageRecorder();
        using var client = new UsageTrackingChatClient(
            inner.Object, usageRecorder, new UsageExecutionContext(), "CTO", "OpenAI", "test-model",
            actualCostCalculator: calculator.Object, financialRecorder: financialRecorder.Object);

        var exception = await Assert.ThrowsAsync<UsageRecordingException>(() => client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic request")],
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Contains("financial result could not be recorded", exception.Message, StringComparison.Ordinal);
        Assert.Single(usageRecorder.GetRecords());
        financialRecorder.Verify(recorder => recorder.RecordFinancial(It.IsAny<UsageCostRecord>()), Times.Never);
    }

    [Fact]
    public async Task COST_114_FinancialFailureDoesNotMaskPrimaryProviderException()
    {
        var providerException = new TimeoutException("Synthetic provider failure");
        var inner = new Mock<IChatClient>(MockBehavior.Strict);
        inner.Setup(client => client.GetResponseAsync(
                It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(providerException);
        inner.Setup(client => client.Dispose());
        var financialRecorder = new Mock<IFinancialUsageRecorder>(MockBehavior.Strict);
        financialRecorder.Setup(recorder => recorder.RecordFinancial(It.IsAny<UsageCostRecord>()))
            .Throws(new InvalidOperationException("Synthetic financial store failure"));
        var calculator = new Mock<IActualUsageCostCalculator>(MockBehavior.Strict);
        calculator.Setup(value => value.Calculate(It.IsAny<TokenUsageRecord>(), It.IsAny<DateTimeOffset>()))
            .Returns((TokenUsageRecord usage, DateTimeOffset calculatedAt) => CreateUnknownCost(usage, calculatedAt));
        var usageRecorder = new InMemoryUsageRecorder();
        using var client = new UsageTrackingChatClient(
            inner.Object, usageRecorder, new UsageExecutionContext(), "CTO", "OpenAI", "test-model",
            actualCostCalculator: calculator.Object, financialRecorder: financialRecorder.Object);

        var exception = await Assert.ThrowsAsync<TimeoutException>(() => client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic request")],
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Same(providerException, exception);
        Assert.Equal(UsageExecutionStatus.Failed, Assert.Single(usageRecorder.GetRecords()).Status);
        financialRecorder.Verify(recorder => recorder.RecordFinancial(It.IsAny<UsageCostRecord>()), Times.Once);
    }

    private static UsageCostRecord CreateUnknownCost(TokenUsageRecord usage, DateTimeOffset calculatedAt) =>
        new(
            usage.RequestId,
            usage.ExecutionId,
            usage.AssignmentId,
            usage.AgentName,
            usage.Provider,
            usage.ActualModel,
            null,
            usage.Currency,
            null,
            null,
            null,
            null,
            UsageCostStatus.Unknown,
            "Synthetic unknown",
            calculatedAt,
            usage.RequestedProcessingTier,
            usage.ActualProcessingTier,
            null,
            usage.RequestedModel,
            usage.OrganizationIdentity,
            usage.EmployeeIdentity,
            usage.PricingRegion,
            null,
            usage.ProviderRequestId,
            usage.ProviderCompletionId,
            usage.StartedAt,
            null,
            usage.MetadataEvidence)
        {
            CacheWriteRetentionTokens = usage.CacheWriteRetentionTokens
        };

    private sealed class ThrowingLegacyCalculator : IUsageCostCalculator
    {
        public UsageCostRecord Calculate(TokenUsageRecord usage) =>
            throw new InvalidOperationException("The legacy financial consumer must not be used.");
    }
}
