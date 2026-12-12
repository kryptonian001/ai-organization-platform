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
using Organization.Contracts.Financial;
using Organization.Contracts.Security;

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

    private static async Task Stream(IChatClient client)
    {
        await foreach (var _ in client.GetStreamingResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic streaming request")], cancellationToken: Cancellation))
        {
        }
    }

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
        await Send(Client(factory));
        Assert.Single(terminal.Requests);
        Assert.Single(calculator.Requests);
        Assert.True(calculator.LastAssessment?.IsEstimated);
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
