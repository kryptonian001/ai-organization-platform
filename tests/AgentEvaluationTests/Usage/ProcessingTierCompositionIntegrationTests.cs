using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Middleware;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenAI;
using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using Xunit;

namespace AgentEvaluationTests.Usage;

public sealed class ProcessingTierCompositionIntegrationTests
{
    private static WebApplicationFactory<Program> CreateFactory(
        SyntheticOpenAIResponseHandler? handler = null,
        IReadOnlyDictionary<string, string?>? overrides = null,
        ExternalProviderRequestGuard? requestGuard = null,
        ClientRetryPolicy? retryPolicy = null)
    {
        var settings = SyntheticIntegrationTestHost.CreateSettings("gpt-6-luna", "synthetic-test-key");
        if (overrides is not null)
        {
            foreach (var (key, value) in overrides)
            {
                settings[key] = value;
            }
        }
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            SyntheticIntegrationTestHost.Configure(builder, "Development", settings, requestGuard);
            if (handler is not null)
            {
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<OpenAIClientOptions>();
                    services.AddSingleton(new OpenAIClientOptions
                    {
                        RetryPolicy = retryPolicy ?? new ClientRetryPolicy(0),
                        Transport = new HttpClientPipelineTransport(new HttpClient(handler, disposeHandler: false))
                    });
                });
            }
        });
    }

    private static SyntheticOpenAIResponseHandler Responses(params string[] bodies) =>
        new(bodies.Select(body => (body, "application/json")));

    private static SyntheticOpenAIResponseHandler FailureResponse(
        HttpStatusCode statusCode,
        int responseCount = 1) =>
        new(
            Enumerable.Repeat(
                ("{\"error\":{\"message\":\"Synthetic provider failure.\",\"type\":\"synthetic_error\",\"code\":\"synthetic_failure\"}}", "application/json"),
                responseCount),
            statusCode);

    [Theory]
    [InlineData("CTO")]
    [InlineData("SRE")]
    [InlineData("SoftwareEngineer")]
    [InlineData("QAEngineer")]
    public async Task FIN_COMP_001_KeyedRolesUseTrackedProviderChain(string role)
    {
        var handler = Responses(SyntheticOpenAIResponses.Completion());
        await using var factory = CreateFactory(handler);
        var client = factory.Services.GetRequiredKeyedService<IChatClient>(role);
        Assert.IsType<UsageTrackingChatClient>(client);
        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "Synthetic request")],
            cancellationToken: TestContext.Current.CancellationToken);
        var requestBody = Assert.Single(handler.Requests);
        OpenAIProcessingTierTests.AssertRequest(requestBody, false);
        AssertOutputTokenLimit(requestBody, 2048);
        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Equal(role, record.AgentName);
        Assert.Equal(ProcessingTiers.Standard, record.RequestedProcessingTier);
        Assert.Equal(ProcessingTiers.Standard, record.ActualProcessingTier);
    }

    [Fact]
    public async Task BND2B_016_NonStreamingCallerRequests512()
    {
        var handler = Responses(SyntheticOpenAIResponses.Completion());
        await using var factory = CreateFactory(handler);
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("SRE");
        await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic request")],
            new ChatOptions { MaxOutputTokens = 512 },
            TestContext.Current.CancellationToken);

        var requestBody = Assert.Single(handler.Requests);
        OpenAIProcessingTierTests.AssertRequest(
            requestBody,
            streaming: false,
            expectedMaximumOutputTokens: 512);
        AssertOutputTokenLimit(requestBody, 512);
    }

    [Theory]
    [InlineData("OpenAI:ProcessingTier", null, "Missing configuration: OpenAI:ProcessingTier")]
    [InlineData("OpenAI:ProcessingTier", "Fast", "Only Standard OpenAI processing is authorized.")]
    [InlineData("Financial:Pricing:Entries:0:ApprovedBy", null, "ApprovedBy")]
    [InlineData("Financial:Pricing:Entries:0:ProcessingTier", "Fast", "No effective pricing definition exists")]
    public async Task FIN_COMP_002_005_InvalidConfigurationFailsStartup(string key, string? value, string expected)
    {
        using var requestGuard = new ExternalProviderRequestGuard();
        await using var factory = CreateFactory(
            overrides: new Dictionary<string, string?> { [key] = value },
            requestGuard: requestGuard);
        var exception = Assert.ThrowsAny<Exception>(() => factory.Services);
        Assert.Contains(expected, exception.ToString(), StringComparison.Ordinal);
        Assert.Equal(0, requestGuard.RequestCount);
    }

    [Fact]
    public async Task FIN_MAF_001_RealAgentEnforcesTier()
    {
        var handler = Responses(SyntheticOpenAIResponses.Completion());
        await using var factory = CreateFactory(handler);
        var agent = factory.Services.GetRequiredKeyedService<AIAgent>("SRE");
        var response = await agent.RunAsync("Synthetic request", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains("Synthetic response", response.Text);
        var requestBody = Assert.Single(handler.Requests);
        OpenAIProcessingTierTests.AssertRequest(requestBody, false);
        AssertOutputTokenLimit(requestBody, 2048);
    }

    public sealed record SyntheticResult(string Value);

    [Fact]
    public async Task FIN_MAF_002_StructuredOutputEnforcesTier()
    {
        var handler = Responses(SyntheticOpenAIResponses.Completion(content: "{\"value\":\"synthetic\"}"));
        await using var factory = CreateFactory(handler);
        var agent = factory.Services.GetRequiredKeyedService<AIAgent>("SRE");
        var response = await agent.RunAsync<SyntheticResult>("Synthetic request", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("synthetic", response.Result.Value);
        var request = Assert.Single(handler.Requests);
        OpenAIProcessingTierTests.AssertRequest(request, false);
        AssertOutputTokenLimit(request, 2048);
        using var json = System.Text.Json.JsonDocument.Parse(request);
        Assert.True(json.RootElement.TryGetProperty("response_format", out _));
    }

    [Fact]
    public async Task FIN_MAF_003_FunctionLoopEnforcesEveryRequest()
    {
        var handler = Responses(SyntheticOpenAIResponses.ToolCall(), SyntheticOpenAIResponses.Completion());
        await using var factory = CreateFactory(handler);
        var calls = 0;
        var tool = AIFunctionFactory.Create(() => { calls++; return "Synthetic tool result"; }, "synthetic_tool");
        var agent = new ChatClientAgent(factory.Services.GetRequiredKeyedService<IChatClient>("SRE"),
            new ChatClientAgentOptions { Name = "SRE", ChatOptions = new ChatOptions { Tools = [tool] } });
        var response = await agent.RunAsync("Use the synthetic tool", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains("Synthetic response", response.Text);
        Assert.Equal(1, calls);
        Assert.Equal(2, handler.Requests.Length);
        var capturedRequestBodies = handler.Requests;
        foreach (var requestBody in capturedRequestBodies)
        {
            OpenAIProcessingTierTests.AssertRequest(requestBody, false);
            AssertOutputTokenLimit(requestBody, 2048);
        }
        Assert.Equal(2, factory.Services.GetRequiredService<IUsageRecorder>().GetRecords().Count);
    }

    [Fact]
    public async Task BND2B_017_NonStreamingCallerRequests2049IsRejectedWithoutSending()
    {
        var handler = Responses(SyntheticOpenAIResponses.Completion());
        await using var factory = CreateFactory(handler);
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("SRE");

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "Synthetic request")],
                new ChatOptions { MaxOutputTokens = 2049 },
                TestContext.Current.CancellationToken));

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task BND2B_018_StreamingCallerRequests512()
    {
        var handler = new SyntheticOpenAIResponseHandler(
            [(SyntheticOpenAIResponses.Stream(), "text/event-stream")]);
        await using var factory = CreateFactory(handler);
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("SRE");

        await foreach (var update in client.GetStreamingResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic request")],
            new ChatOptions { MaxOutputTokens = 512 },
            TestContext.Current.CancellationToken))
        {
            Assert.NotNull(update);
        }

        var requestBody = Assert.Single(handler.Requests);
        OpenAIProcessingTierTests.AssertRequest(
            requestBody,
            streaming: true,
            expectedMaximumOutputTokens: 512);
        AssertOutputTokenLimit(requestBody, 512);
    }

    [Fact]
    public async Task BND2B_019_StreamingCallerRequests2049IsRejectedWithoutSending()
    {
        var handler = new SyntheticOpenAIResponseHandler([]);
        await using var factory = CreateFactory(handler);
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("SRE");

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
        {
            await foreach (var update in client.GetStreamingResponseAsync(
                [new ChatMessage(ChatRole.User, "Synthetic request")],
                new ChatOptions { MaxOutputTokens = 2049 },
                TestContext.Current.CancellationToken))
            {
                Assert.NotNull(update);
            }
        });

        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task BND2B_020_ApplicationClientHttp500SendsOnceAndThrowsProviderException()
    {
        var handler = FailureResponse(HttpStatusCode.InternalServerError);
        await using var factory = CreateFactory(handler);
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("SRE");

        await Assert.ThrowsAsync<ClientResultException>(() =>
            client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "Synthetic request")],
                cancellationToken: TestContext.Current.CancellationToken));

        Assert.Single(handler.Requests);

        var recorder = factory.Services
            .GetRequiredService<IUsageRecorder>();

        AssertFailedUsageRecord(
            recorder,
            expectedAgentName: "SRE",
            expectedStreaming: false);
    }

    [Fact]
    public async Task BND2B_021_ApplicationStreamingClientHttp503SendsOnceAndThrowsProviderException()
    {
        var handler = FailureResponse(HttpStatusCode.ServiceUnavailable);
        await using var factory = CreateFactory(handler);
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("SRE");

        await Assert.ThrowsAsync<ClientResultException>(async () =>
        {
            await foreach (var update in client.GetStreamingResponseAsync(
                [new ChatMessage(ChatRole.User, "Synthetic request")],
                cancellationToken: TestContext.Current.CancellationToken))
            {
                Assert.NotNull(update);
            }
        });

        Assert.Single(handler.Requests);

        var recorder = factory.Services
            .GetRequiredService<IUsageRecorder>();

        AssertFailedUsageRecord(
            recorder,
            expectedAgentName: "SRE",
            expectedStreaming: true);
    }

    [Fact]
    public async Task BND2B_022_AllFourKeyedClientsResolveInOneApplicationInstance()
    {
        await using var factory = CreateFactory();
        var serviceProvider = factory.Services;

        foreach (var role in new[] { "CTO", "SRE", "SoftwareEngineer", "QAEngineer" })
        {
            Assert.IsType<UsageTrackingChatClient>(
                serviceProvider.GetRequiredKeyedService<IChatClient>(role));
        }
    }

    [Fact]
    public async Task BND2B_023_ApplicationClientOverridesRetryEnabledHostOptions()
    {
        var handler = FailureResponse(HttpStatusCode.InternalServerError, responseCount: 4);
        await using var factory = CreateFactory(
            handler,
            retryPolicy: new ClientRetryPolicy(3));
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("SRE");

        await Assert.ThrowsAsync<ClientResultException>(() =>
            client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "Synthetic request")],
                cancellationToken: TestContext.Current.CancellationToken));

        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task BND2B_024_StreamingCallerWithoutLimitUses2048()
    {
        var handler = new SyntheticOpenAIResponseHandler(
            [(SyntheticOpenAIResponses.Stream(), "text/event-stream")]);
        await using var factory = CreateFactory(handler);
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("SRE");

        await foreach (var update in client.GetStreamingResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic request")],
            cancellationToken: TestContext.Current.CancellationToken))
        {
            Assert.NotNull(update);
        }

        var requestBody = Assert.Single(handler.Requests);
        OpenAIProcessingTierTests.AssertRequest(requestBody, streaming: true);
        AssertOutputTokenLimit(requestBody, 2048);
    }

    [Fact]
    public async Task FIN_MAF_004_SequentialWorkflowEnforcesEveryRequest()
    {
        var handler = new SyntheticOpenAIResponseHandler(
            Enumerable.Repeat((SyntheticOpenAIResponses.Stream(), "text/event-stream"), 4));
        await using var factory = CreateFactory(handler);
        var agent = factory.Services.GetRequiredKeyedService<AIAgent>("incident-investigation-agent");
        await agent.RunAsync("Synthetic incident", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(4, handler.Requests.Length);
        var capturedRequestBodies = handler.Requests;
        foreach (var requestBody in capturedRequestBodies)
        {
            OpenAIProcessingTierTests.AssertRequest(requestBody, true);
            AssertOutputTokenLimit(requestBody, 2048);
        }
        var records = factory.Services.GetRequiredService<IUsageRecorder>().GetRecords();
        Assert.Equal(new[] { "SRE", "SoftwareEngineer", "QAEngineer", "CTO" }, records.Select(r => r.AgentName));
        Assert.All(records, record => Assert.Equal(ProcessingTiers.Standard, record.ActualProcessingTier));
    }

    private static void AssertOutputTokenLimit(
    string requestBody,
    int expectedMaximum)
    {
        using var document =
            System.Text.Json.JsonDocument.Parse(requestBody);

        var root = document.RootElement;

        Assert.True(
            root.TryGetProperty(
                "max_completion_tokens",
                out var maximum));

        Assert.Equal(
            System.Text.Json.JsonValueKind.Number,
            maximum.ValueKind);

        Assert.Equal(
            expectedMaximum,
            maximum.GetInt32());
    }

    private static void AssertFailedUsageRecord(
    IUsageRecorder recorder,
    string expectedAgentName,
    bool expectedStreaming)
    {
        var record = Assert.Single(recorder.GetRecords());

        Assert.NotEqual(Guid.Empty, record.RequestId);

        Assert.Equal(
            UsageExecutionStatus.Failed,
            record.Status);

        Assert.Equal(
            expectedAgentName,
            record.AgentName);

        Assert.Equal("OpenAI", record.Provider);

        Assert.Equal(
            "gpt-6-luna",
            record.RequestedModel);

        Assert.Equal(
            "Standard",
            record.RequestedProcessingTier);

        Assert.Equal(
            expectedStreaming,
            record.IsStreaming);

        Assert.Equal(
            "ClientResultException",
            record.ErrorType);

        Assert.Null(record.InputTokens);
        Assert.Null(record.OutputTokens);
        Assert.Null(record.TotalTokens);
        Assert.Null(record.CachedInputTokens);

        Assert.False(record.HasUsageData);
        Assert.False(record.HasCompleteTokenCounts);

        Assert.NotEqual(
            default(DateTimeOffset),
            record.StartedAt);

        Assert.NotEqual(
            default(DateTimeOffset),
            record.CompletedAt);

        Assert.True(
            record.CompletedAt >= record.StartedAt);

        Assert.True(
            record.Duration >= TimeSpan.Zero);
    }
}
