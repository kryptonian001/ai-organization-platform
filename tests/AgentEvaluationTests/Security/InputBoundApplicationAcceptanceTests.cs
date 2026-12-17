using System.Collections.Concurrent;
using System.Text;
using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using AI.OpenAI.Financial;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Organization.Application.Exceptions;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Security;
using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Financial;
using Organization.Contracts.Security;
using Organization.Contracts.Usage;

namespace AgentEvaluationTests.Security;

public sealed class InputBoundApplicationAcceptanceTests
{
    private const string LimitKey = "Security:ProviderRequestPolicy:MaximumInputTokens";
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static WebApplicationFactory<Program> CreateFactory(
        HttpMessageHandler terminal,
        IInputTokenBoundCalculator? calculator = null,
        IReadOnlyDictionary<string, string?>? overrides = null,
        Action<IServiceCollection>? configureServices = null)
    {
        var settings = SyntheticIntegrationTestHost.CreateSettings();
        if (overrides is not null)
        {
            foreach (var (key, value) in overrides)
                settings[key] = value;
        }

        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                configuration.Sources.Clear();
                configuration.AddInMemoryCollection(settings);
            });
            builder.ConfigureTestServices(services =>
            {
                SyntheticIntegrationTestHost.RegisterSyntheticPricingScheduleValidator(services);
                SyntheticIntegrationTestHost.RegisterSyntheticFinancialAuthority(services, settings);
                SyntheticIntegrationTestHost.RegisterSyntheticExecutionContext(services);
                SyntheticIntegrationTestHost.RegisterTerminalHandler(services, terminal);
                if (calculator is not null)
                {
                    services.RemoveAll<IInputTokenBoundCalculator>();
                    services.AddSingleton(calculator);
                }
                configureServices?.Invoke(services);
            });
        });
    }

    private static SyntheticOpenAIResponseHandler Responses(params string[] bodies) =>
        new(bodies.Select(body => (body, "application/json")));

    private static IChatClient Client(WebApplicationFactory<Program> factory, string role = "SRE") =>
        factory.Services.GetRequiredKeyedService<IChatClient>(role);

    private static Task<ChatResponse> Send(IChatClient client, string text = "Synthetic request") =>
        client.GetResponseAsync([new ChatMessage(ChatRole.User, text)], cancellationToken: Cancellation);

    private static async Task Stream(IChatClient client, string text = "Synthetic streaming request")
    {
        await foreach (var _ in client.GetStreamingResponseAsync(
            [new ChatMessage(ChatRole.User, text)], cancellationToken: Cancellation))
        {
        }
    }

    private static WebApplicationFactory<Program> CreateEstimatedFactory(
        HttpMessageHandler terminal,
        int maximumInputTokens = 16384)
    {
        return CreateFactory(
            terminal,
            overrides: new Dictionary<string, string?>
            {
                [LimitKey] = maximumInputTokens.ToString(System.Globalization.CultureInfo.InvariantCulture)
            },
            configureServices: services =>
            {
                services.RemoveAll<InputTokenEstimationPolicy>();
                services.AddSingleton(SyntheticRequestPolicy.CreateAllowEstimatesPolicy());

                services.RemoveAll<IInputTokenBoundCalculator>();
                services.AddSingleton<OpenAIInputTokenBoundCalculator>();
                services.AddSingleton<RecordingProductionEstimator>();
                services.AddSingleton<IInputTokenBoundCalculator>(sp =>
                    sp.GetRequiredService<RecordingProductionEstimator>());

                services.RemoveAll<IProviderRequestAuthorizationContext>();
                services.AddSingleton<ObservedApplicationAuthorizationContext>();
                services.AddSingleton<IProviderRequestAuthorizationContext>(sp =>
                    sp.GetRequiredService<ObservedApplicationAuthorizationContext>());
            });
    }

    private static long EstimateSerializedLength(int byteLength) =>
        checked((((long)byteLength * 125 + 99L) / 100L) + 256L);

    [Fact]
    public async Task INPUT_INT_001_ProductionCompositionUsesRealCalculator()
    {
        using var guard = new ExternalProviderRequestGuard();
        await using var factory = CreateFactory(guard);
        var calculators = factory.Services.GetServices<IInputTokenBoundCalculator>();
        Assert.IsType<OpenAIInputTokenBoundCalculator>(Assert.Single(calculators));
        Assert.Equal(16384, factory.Services.GetRequiredService<ProviderRequestPolicy>().MaximumInputTokens);
        var estimationPolicy = factory.Services.GetRequiredService<InputTokenEstimationPolicy>();
        Assert.Equal(InputTokenAssessmentMode.VerifiedOnly, estimationPolicy.Mode);
        Assert.Equal(125, estimationPolicy.SafetyPercentage);
        Assert.Equal(256, estimationPolicy.FramingAllowanceTokens);
        Assert.Same(estimationPolicy, factory.Services.GetRequiredService<InputTokenEstimationPolicy>());
        Assert.Equal(0, guard.RequestCount);
    }

    [Theory]
    [InlineData("CTO")]
    [InlineData("SRE")]
    [InlineData("SoftwareEngineer")]
    [InlineData("QAEngineer")]
    public async Task INPUT_INT_002_ProductionNonStreamingFailsClosedForEveryRole(string role)
    {
        using var guard = new ExternalProviderRequestGuard();
        await using var factory = CreateFactory(guard);
        var error = await Assert.ThrowsAsync<ProviderRequestRejectedException>(() => Send(Client(factory, role)));
        Assert.Contains("verified input-token bound", error.Reason);
        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task ProductionStreamingFailsClosed()
    {
        using var guard = new ExternalProviderRequestGuard();
        await using var factory = CreateFactory(guard);
        var error = await Assert.ThrowsAsync<ProviderRequestRejectedException>(() => Stream(Client(factory)));
        Assert.Contains("verified input-token bound", error.Reason);
        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task ProductionAgentFailsClosed()
    {
        using var guard = new ExternalProviderRequestGuard();
        await using var factory = CreateFactory(guard);
        var agent = factory.Services.GetRequiredKeyedService<AIAgent>("SRE");
        var error = await Assert.ThrowsAsync<ProviderRequestRejectedException>(async () =>
            await agent.RunAsync("Synthetic request", cancellationToken: Cancellation));
        Assert.Contains("verified input-token bound", error.Reason);
        Assert.Equal(0, guard.RequestCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("invalid")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("16385")]
    [InlineData("2147483648")]
    public async Task INPUT_INT_003_004_005_InvalidTrustedInputLimitsFailStartup(string? limit)
    {
        using var guard = new ExternalProviderRequestGuard();
        await using var factory = CreateFactory(guard, overrides: new Dictionary<string, string?> { [LimitKey] = limit });
        var error = Assert.Throws<InvalidOperationException>(() => factory.Services);
        Assert.True(error.Message.Contains("MaximumInputTokens", StringComparison.Ordinal) ||
                    error.Message.Contains("input-token limit", StringComparison.Ordinal));
        Assert.Equal(0, guard.RequestCount);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("512", 512)]
    [InlineData("16384", 16384)]
    public async Task ApprovedTrustedInputLimitsLoad(string limit, int expected)
    {
        using var guard = new ExternalProviderRequestGuard();
        await using var factory = CreateFactory(guard, overrides: new Dictionary<string, string?> { [LimitKey] = limit });
        Assert.Equal(expected, factory.Services.GetRequiredService<ProviderRequestPolicy>().MaximumInputTokens);
        Assert.IsType<OpenAIInputTokenBoundCalculator>(factory.Services.GetRequiredService<IInputTokenBoundCalculator>());
        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task INPUT_INT_010_SyntheticBoundAboveNarrowedTrustedLimitIsRejected()
    {
        using var guard = new ExternalProviderRequestGuard();
        var calculator = new RecordingCalculator(513);
        await using var factory = CreateFactory(guard, calculator, new Dictionary<string, string?> { [LimitKey] = "512" });
        var error = await Assert.ThrowsAsync<ProviderRequestRejectedException>(() => Send(Client(factory)));
        Assert.Contains("exceeds trusted request policy", error.Reason);
        Assert.Single(calculator.Requests);
        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task INPUT_INT_009_SyntheticBoundAtNarrowedTrustedLimitPasses()
    {
        using var terminal = Responses(SyntheticOpenAIResponses.Completion());
        var calculator = new RecordingCalculator(512);
        await using var factory = CreateFactory(terminal, calculator, new Dictionary<string, string?> { [LimitKey] = "512" });
        var response = await Send(Client(factory), "Boundary marker");
        Assert.Contains("Synthetic response", response.Text);
        var request = Assert.Single(terminal.Requests);
        Assert.Equal(request, Assert.Single(calculator.Requests));
        Assert.Contains("Boundary marker", request);
        Assert.Equal(512, factory.Services.GetRequiredService<ProviderRequestPolicy>().MaximumInputTokens);
    }

    [Fact]
    public async Task SyntheticStreamingPassesThroughComposedGate()
    {
        using var terminal = new SyntheticOpenAIResponseHandler([(SyntheticOpenAIResponses.Stream(), "text/event-stream")]);
        var calculator = new RecordingCalculator(1024);
        await using var factory = CreateFactory(terminal, calculator);
        await Stream(Client(factory));
        Assert.Equal(Assert.Single(terminal.Requests), Assert.Single(calculator.Requests));
    }

    [Theory]
    [InlineData(InputTokenBoundStatus.Unverified, 100, "evidence")]
    [InlineData(InputTokenBoundStatus.Unsupported, 100, "evidence")]
    [InlineData(InputTokenBoundStatus.Verified, 0, "evidence")]
    [InlineData(InputTokenBoundStatus.Verified, 100, null)]
    public async Task SyntheticUnverifiedEvidenceFailsClosed(InputTokenBoundStatus status, long count, string? evidence)
    {
        using var guard = new ExternalProviderRequestGuard();
        var calculator = new RecordingCalculator(count, status, evidence);
        await using var factory = CreateFactory(guard, calculator);
        var error = await Assert.ThrowsAsync<ProviderRequestRejectedException>(() => Send(Client(factory)));
        Assert.Contains("verified input-token bound", error.Reason);
        Assert.Single(calculator.Requests);
        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task EachSyntheticAgentToolRequestIsReevaluated()
    {
        using var terminal = Responses(SyntheticOpenAIResponses.ToolCall(), SyntheticOpenAIResponses.Completion());
        var calculator = new RecordingCalculator(1024);
        await using var factory = CreateFactory(terminal, calculator);
        var calls = 0;
        var tool = AIFunctionFactory.Create(() => { calls++; return "Synthetic tool result"; }, "synthetic_tool");
        var agent = new ChatClientAgent(Client(factory), new ChatClientAgentOptions
        {
            Name = "SRE", ChatOptions = new ChatOptions { Tools = [tool] }
        });
        var response = await agent.RunAsync("Use the synthetic tool", cancellationToken: Cancellation);
        Assert.Contains("Synthetic response", response.Text);
        Assert.Equal(1, calls);
        Assert.Equal(2, terminal.Requests.Length);
        Assert.Equal(terminal.Requests, calculator.Requests);
        Assert.Contains("Synthetic tool result", calculator.Requests[1]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActualSerializedRequestIsEstimatedAndTransmitted(bool streaming)
    {
        using var terminal = streaming
            ? new SyntheticOpenAIResponseHandler([(SyntheticOpenAIResponses.Stream(), "text/event-stream")])
            : Responses(SyntheticOpenAIResponses.Completion());
        await using var factory = CreateEstimatedFactory(terminal);
        var estimator = factory.Services.GetRequiredService<RecordingProductionEstimator>();
        Assert.IsType<OpenAIInputTokenBoundCalculator>(estimator.Inner);
        Assert.Same(estimator, factory.Services.GetRequiredService<IInputTokenBoundCalculator>());

        var exception = await Assert.ThrowsAsync<ProviderRequestRejectedException>(async () =>
        {
            if (streaming)
                await Stream(Client(factory));
            else
                await Send(Client(factory));
        });

        Assert.Contains("verified positive input-token maximum", exception.Reason);
        Assert.Empty(terminal.Requests);
        var expectedEstimate = EstimateSerializedLength(
            Encoding.UTF8.GetByteCount(estimator.LastSerializedRequest!));
        Assert.Equal(expectedEstimate, estimator.LastAssessment?.EstimatedInputTokens);
        Assert.True(estimator.LastAssessment?.IsEstimated);
        Assert.True(expectedEstimate <= factory.Services.GetRequiredService<ProviderRequestPolicy>().MaximumInputTokens);
        Assert.Equal(streaming, factory.Services.GetRequiredService<ObservedApplicationAuthorizationContext>().Authorizations.Single().IsStreaming);
        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Equal(UsageExecutionStatus.Failed, record.Status);
        Assert.Null(record.InputTokens);
        Assert.Null(record.OutputTokens);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActualEstimatorRejectsAboveCeilingBeforeTerminalAndConsumption(bool streaming)
    {
        using var guard = new ExternalProviderRequestGuard();
        await using var factory = CreateEstimatedFactory(guard, maximumInputTokens: 512);
        var estimator = factory.Services.GetRequiredService<RecordingProductionEstimator>();
        var context = factory.Services.GetRequiredService<ObservedApplicationAuthorizationContext>();
        var longPrompt = new string('x', 4096);

        var error = await Assert.ThrowsAsync<ProviderRequestRejectedException>(async () =>
        {
            if (streaming)
            {
                await Stream(Client(factory), longPrompt);
            }
            else
            {
                await Send(Client(factory), longPrompt);
            }
        });

        Assert.Contains("exceeds trusted request policy", error.Reason);
        Assert.IsType<OpenAIInputTokenBoundCalculator>(estimator.Inner);
        Assert.True(estimator.LastAssessment?.IsEstimated);
        Assert.True(estimator.LastAssessment!.EstimatedInputTokens > 512);
        Assert.Equal(0, context.ConsumeCount);
        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task EstimatedRequestRecordsProviderUsageAndPreservesCorrelation()
    {
        using var terminal = Responses(SyntheticOpenAIResponses.Completion());
        await using var factory = CreateEstimatedFactory(terminal);
        var services = factory.Services;
        var executionId = Guid.NewGuid();
        var assignmentId = Guid.NewGuid();
        var usageContext = services.GetRequiredService<UsageExecutionContext>();

        using (usageContext.BeginScope(executionId, assignmentId))
        {
            await Assert.ThrowsAsync<ProviderRequestRejectedException>(
                () => Send(Client(factory, "CTO"), "Correlated estimated request"));
        }

        Assert.Empty(terminal.Requests);
        var record = Assert.Single(services.GetRequiredService<IUsageRecorder>().GetRecords());
        var estimate = services.GetRequiredService<RecordingProductionEstimator>().LastAssessment!.EstimatedInputTokens;
        var authorization = Assert.Single(services.GetRequiredService<ObservedApplicationAuthorizationContext>().Authorizations);
        Assert.NotEqual(Guid.Empty, record.RequestId);
        Assert.Equal(authorization.RequestId, record.RequestId);
        Assert.Equal(executionId, record.ExecutionId);
        Assert.Equal(assignmentId, record.AssignmentId);
        Assert.Equal("CTO", record.AgentName);
        Assert.Equal("OpenAI", record.Provider);
        Assert.Equal("gpt-6-luna", record.RequestedModel);
        Assert.True(estimate > 0);
        Assert.Null(record.InputTokens);
        Assert.Null(record.OutputTokens);
        Assert.Equal(UsageExecutionStatus.Failed, record.Status);
        Assert.False(record.IsStreaming);
    }

    [Fact]
    public async Task EstimatedRequestWithoutReportedUsageKeepsUsageUnknown()
    {
        using var terminal = Responses("""{"id":"chatcmpl-no-usage","object":"chat.completion","created":1767225600,"model":"gpt-6-luna","choices":[{"index":0,"message":{"role":"assistant","content":"Synthetic response"},"finish_reason":"stop"}]}""");
        await using var factory = CreateEstimatedFactory(terminal);
        await Assert.ThrowsAsync<ProviderRequestRejectedException>(() => Send(Client(factory)));
        Assert.Empty(terminal.Requests);
        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Null(record.InputTokens);
        Assert.Null(record.OutputTokens);
        Assert.Null(record.TotalTokens);
        Assert.Null(record.CachedInputTokens);
        Assert.Equal(UsageExecutionStatus.Failed, record.Status);
    }

    [Fact]
    public async Task EstimatedStreamingUsageAggregationRecordsProviderCountsOnce()
    {
        using var terminal = new SyntheticOpenAIResponseHandler([(SyntheticOpenAIResponses.Stream(), "text/event-stream")]);
        await using var factory = CreateEstimatedFactory(terminal);
        var executionId = Guid.NewGuid();
        var assignmentId = Guid.NewGuid();
        using (factory.Services.GetRequiredService<UsageExecutionContext>().BeginScope(executionId, assignmentId))
        {
            await Assert.ThrowsAsync<ProviderRequestRejectedException>(() => Stream(Client(factory, "SRE")));
        }

        Assert.Empty(terminal.Requests);
        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Null(record.InputTokens);
        Assert.Null(record.OutputTokens);
        Assert.Null(record.TotalTokens);
        Assert.Null(record.CachedInputTokens);
        Assert.Equal(executionId, record.ExecutionId);
        Assert.Equal(assignmentId, record.AssignmentId);
        Assert.Equal("SRE", record.AgentName);
        Assert.Equal("OpenAI", record.Provider);
        Assert.Equal("gpt-6-luna", record.RequestedModel);
        Assert.True(record.IsStreaming);
        Assert.Equal(UsageExecutionStatus.Failed, record.Status);
    }

    [Fact]
    public async Task ActualEstimatorReevaluatesEachToolLoopRequestWithoutDuplicateAccounting()
    {
        using var terminal = Responses(SyntheticOpenAIResponses.ToolCall(), SyntheticOpenAIResponses.Completion());
        await using var factory = CreateEstimatedFactory(terminal);
        var services = factory.Services;
        var executionId = Guid.NewGuid();
        var assignmentId = Guid.NewGuid();
        var calls = 0;
        var tool = AIFunctionFactory.Create(() => { calls++; return "Synthetic tool result"; }, "synthetic_tool");
        var agent = new ChatClientAgent(Client(factory, "SRE"), new ChatClientAgentOptions
        {
            Name = "SRE",
            ChatOptions = new ChatOptions { Tools = [tool] }
        });

        using (services.GetRequiredService<UsageExecutionContext>().BeginScope(executionId, assignmentId))
        {
            await Assert.ThrowsAsync<ProviderRequestRejectedException>(() =>
                agent.RunAsync("Use the synthetic tool", cancellationToken: Cancellation));
        }

        Assert.Equal(0, calls);
        Assert.Empty(terminal.Requests);
        var estimator = services.GetRequiredService<RecordingProductionEstimator>();
        Assert.Equal(1, estimator.CalculationCount);
        var record = Assert.Single(services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Equal(executionId, record.ExecutionId);
        Assert.Equal(assignmentId, record.AssignmentId);
        Assert.Equal("SRE", record.AgentName);
        Assert.Equal("OpenAI", record.Provider);
        Assert.Equal("gpt-6-luna", record.RequestedModel);
        Assert.Equal(UsageExecutionStatus.Failed, record.Status);
        Assert.Null(record.InputTokens);
    }

    [Fact]
    public async Task EstimatedRejectionRecordsNoProviderUsage()
    {
        using var guard = new ExternalProviderRequestGuard();
        await using var factory = CreateEstimatedFactory(guard, maximumInputTokens: 512);
        var error = await Assert.ThrowsAsync<ProviderRequestRejectedException>(() => Send(Client(factory), new string('x', 4096)));
        Assert.Contains("exceeds trusted request policy", error.Reason);
        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Equal(UsageExecutionStatus.Failed, record.Status);
        Assert.Null(record.InputTokens);
        Assert.Null(record.OutputTokens);
        Assert.Null(record.TotalTokens);
        Assert.Null(record.CachedInputTokens);
        Assert.False(record.HasUsageData);
        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task EstimatedExecutionCancellationRetainsCancelledSemanticsWithoutDuplicateRecords()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        using var terminal = new CancellationTerminalHandler(cancellation);
        await using var factory = CreateEstimatedFactory(terminal);
        var client = Client(factory);
        await Assert.ThrowsAsync<ProviderRequestRejectedException>(() =>
            client.GetResponseAsync([new ChatMessage(ChatRole.User, "Reject estimated request")], cancellationToken: cancellation.Token));
        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Equal(UsageExecutionStatus.Failed, record.Status);
        Assert.Null(record.InputTokens);
        Assert.Null(record.OutputTokens);
        Assert.Null(record.TotalTokens);
        Assert.False(record.HasUsageData);
        Assert.Equal(1, factory.Services.GetRequiredService<RecordingProductionEstimator>().CalculationCount);
        Assert.Equal(0, terminal.RequestCount);
    }

    [Fact]
    public async Task ProductionAllowEstimatesStartupIsRejected()
    {
        using var guard = new ExternalProviderRequestGuard();
        await using var factory = CreateFactory(guard, overrides: new Dictionary<string, string?>
        {
            ["Security:InputTokenEstimationPolicy:Mode"] = "AllowEstimates"
        });
        var error = Assert.Throws<InvalidOperationException>(() => factory.Services);
        Assert.Equal("Estimated input-token authorization requires implemented monetary reservation enforcement.", error.Message);
        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task IsolatedAllowEstimatesSyntheticAssessmentPassesAndPreservesEstimate()
    {
        using var terminal = Responses(SyntheticOpenAIResponses.Completion());
        var calculator = new EstimatedRecordingCalculator(1024);
        await using var factory = CreateFactory(terminal, calculator, configureServices: services =>
        {
            services.RemoveAll<InputTokenEstimationPolicy>();
            services.AddSingleton(SyntheticRequestPolicy.CreateAllowEstimatesPolicy());
        });
        var exception = await Assert.ThrowsAsync<ProviderRequestRejectedException>(
            () => Send(Client(factory)));
        Assert.Contains("verified positive input-token maximum", exception.Reason);
        Assert.Empty(terminal.Requests);
        Assert.Single(calculator.Requests);
        Assert.True(calculator.LastAssessment?.IsEstimated);
        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Equal(UsageExecutionStatus.Failed, record.Status);
        Assert.Null(record.InputTokens);
    }

    [Fact]
    public async Task INPUT_INT_012_SyntheticReplacementIsIsolatedFromProductionHost()
    {
        using var terminal = Responses(SyntheticOpenAIResponses.Completion());
        using var guard = new ExternalProviderRequestGuard();
        var calculator = new RecordingCalculator(1024);
        await using var synthetic = CreateFactory(terminal, calculator);
        await using var production = CreateFactory(guard);
        Assert.Same(calculator, synthetic.Services.GetRequiredService<IInputTokenBoundCalculator>());
        Assert.IsType<OpenAIInputTokenBoundCalculator>(production.Services.GetRequiredService<IInputTokenBoundCalculator>());
        await Send(Client(synthetic));
        var error = await Assert.ThrowsAsync<ProviderRequestRejectedException>(() => Send(Client(production)));
        Assert.Contains("verified input-token bound", error.Reason);
        Assert.Single(calculator.Requests);
        Assert.Single(terminal.Requests);
        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task INPUT_INT_006_MissingCalculatorFailsMandatoryStartupResolution()
    {
        using var guard = new ExternalProviderRequestGuard();
        await using var factory = CreateFactory(guard, configureServices: services =>
            services.RemoveAll<IInputTokenBoundCalculator>());

        var error = Assert.Throws<InvalidOperationException>(() => factory.Services);
        Assert.Contains(nameof(IInputTokenBoundCalculator), error.Message);
        Assert.Equal(0, guard.RequestCount);
    }

    [Fact]
    public async Task INPUT_INT_011_StartupPolicyRemainsNarrowAfterConfigurationMutation()
    {
        using var guard = new ExternalProviderRequestGuard();
        var calculator = new RecordingCalculator(513);
        await using var factory = CreateFactory(guard, calculator,
            new Dictionary<string, string?> { [LimitKey] = "512" });
        var services = factory.Services;
        var policy = services.GetRequiredService<ProviderRequestPolicy>();
        var configuration = services.GetRequiredService<IConfiguration>();
        Assert.Equal(512, policy.MaximumInputTokens);
        Assert.Equal("512", configuration[LimitKey]);

        configuration[LimitKey] = "16384";

        Assert.Equal("16384", configuration[LimitKey]);
        Assert.Same(policy, services.GetRequiredService<ProviderRequestPolicy>());
        Assert.Equal(512, policy.MaximumInputTokens);
        var error = await Assert.ThrowsAsync<ProviderRequestRejectedException>(() => Send(Client(factory)));
        Assert.Contains("exceeds trusted request policy", error.Reason);
        Assert.Single(calculator.Requests);
        Assert.Equal(0, guard.RequestCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task INPUT_INT_007_008_ExcessiveBoundRejectsBeforeAuthorizationConsumption(bool streaming)
    {
        using var guard = new ExternalProviderRequestGuard();
        var calculator = new RecordingCalculator(16385);
        await using var factory = CreateFactory(guard, calculator, configureServices: services =>
        {
            services.RemoveAll<IProviderRequestAuthorizationContext>();
            services.AddSingleton<ObservedAuthorizationContext>();
            services.AddSingleton<IProviderRequestAuthorizationContext>(sp =>
                sp.GetRequiredService<ObservedAuthorizationContext>());
        });
        var client = Client(factory);
        var context = factory.Services.GetRequiredService<ObservedAuthorizationContext>();
        var error = await Assert.ThrowsAsync<ProviderRequestRejectedException>(
            () => streaming ? Stream(client) : Send(client));
        Assert.Contains("exceeds trusted request policy", error.Reason);
        Assert.Single(calculator.Requests);
        Assert.Equal(1, context.ScopeCount);
        Assert.Equal(0, context.ConsumeCount);
        Assert.Null(context.Current);
        Assert.Equal(0, guard.RequestCount);
    }

    private sealed class RecordingProductionEstimator(
        OpenAIInputTokenBoundCalculator inner) : IInputTokenBoundCalculator
    {
        public OpenAIInputTokenBoundCalculator Inner { get; } = inner;
        public int CalculationCount { get; private set; }
        public InputTokenBound? LastAssessment { get; private set; }
        public string? LastSerializedRequest { get; private set; }

        public InputTokenBound Calculate(string provider, string model, ReadOnlyMemory<byte> serializedRequest)
        {
            CalculationCount++;
            LastSerializedRequest = Encoding.UTF8.GetString(serializedRequest.Span);
            LastAssessment = Inner.Calculate(provider, model, serializedRequest);
            return LastAssessment;
        }
    }

    private sealed class ObservedApplicationAuthorizationContext(
        TimeProvider timeProvider,
        IProviderRequestPolicyEvaluator policyEvaluator) : IProviderRequestAuthorizationContext
    {
        private readonly ProviderRequestAuthorizationContext _inner = new(timeProvider, policyEvaluator);
        private int _consumeCount;
        public List<ProviderRequestAuthorization> Authorizations { get; } = [];
        public int ConsumeCount => Volatile.Read(ref _consumeCount);
        public ProviderRequestAuthorization? Current => _inner.Current;

        public IDisposable BeginScope(ProviderRequestAuthorization authorization)
        {
            Authorizations.Add(authorization);
            return _inner.BeginScope(authorization);
        }

        public bool TryConsume(Guid requestId)
        {
            Interlocked.Increment(ref _consumeCount);
            return _inner.TryConsume(requestId);
        }
    }

    private sealed class CancellationTerminalHandler(
        CancellationTokenSource cancellation) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestCount++;
            cancellation.Cancel();
            return Task.FromCanceled<HttpResponseMessage>(cancellationToken);
        }
    }

    private sealed class EstimatedRecordingCalculator(long count) : IInputTokenBoundCalculator
    {
        private readonly ConcurrentQueue<string> _requests = new();
        public string[] Requests => _requests.ToArray();
        public InputTokenBound? LastAssessment { get; private set; }

        public InputTokenBound Calculate(string provider, string model, ReadOnlyMemory<byte> serializedRequest)
        {
            _requests.Enqueue(Encoding.UTF8.GetString(serializedRequest.Span));
            LastAssessment = new InputTokenBound(
                InputTokenBoundStatus.Estimated,
                null,
                "OpenAI.ChatCompletions.Utf8Bytes.v1",
                "FIN-BOUND-002E-B:ADR-EST-001",
                null,
                count);
            return LastAssessment;
        }
    }

    private sealed class ObservedAuthorizationContext(
        TimeProvider timeProvider,
        IProviderRequestPolicyEvaluator policyEvaluator) : IProviderRequestAuthorizationContext
    {
        private readonly ProviderRequestAuthorizationContext _inner = new(timeProvider, policyEvaluator);
        private int _scopeCount;
        private int _consumeCount;
        public int ScopeCount => Volatile.Read(ref _scopeCount);
        public int ConsumeCount => Volatile.Read(ref _consumeCount);
        public ProviderRequestAuthorization? Current => _inner.Current;

        public IDisposable BeginScope(ProviderRequestAuthorization authorization)
        {
            Interlocked.Increment(ref _scopeCount);
            return _inner.BeginScope(authorization);
        }

        public bool TryConsume(Guid requestId)
        {
            Interlocked.Increment(ref _consumeCount);
            return _inner.TryConsume(requestId);
        }
    }

    private sealed class RecordingCalculator(
        long count,
        InputTokenBoundStatus status = InputTokenBoundStatus.Verified,
        string? evidence = "SYNTHETIC-TEST-EVIDENCE") : IInputTokenBoundCalculator
    {
        private readonly ConcurrentQueue<string> _requests = new();
        public string[] Requests => _requests.ToArray();

        public InputTokenBound Calculate(string provider, string model, ReadOnlyMemory<byte> serializedRequest)
        {
            Assert.Equal("OpenAI", provider);
            Assert.Equal("gpt-6-luna", model);
            _requests.Enqueue(Encoding.UTF8.GetString(serializedRequest.Span));
            return new InputTokenBound(status, count, "Synthetic.TestOnly", evidence, null);
        }
    }
}
