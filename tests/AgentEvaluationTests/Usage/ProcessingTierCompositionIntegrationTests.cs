using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using AI.OpenAI;
using AI.OpenAI.Transport;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenAI;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Security;
using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Financial;
using Organization.Contracts.Security;
using Organization.Contracts.Usage;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Collections.Concurrent;
using System.Net;
using AI.OpenAI.Middleware;
using Organization.Application.Exceptions;

namespace AgentEvaluationTests.Usage;

public sealed class ProcessingTierCompositionIntegrationTests
{
    private static WebApplicationFactory<Program> CreateFactory(
        SyntheticOpenAIResponseHandler? handler = null,
        IReadOnlyDictionary<string, string?>? overrides = null,
        ExternalProviderRequestGuard? requestGuard = null,
        ClientRetryPolicy? retryPolicy = null,
        IProviderRequestAuthorizationContext? authorizationContext = null,
        OpenAIClientOptions? hostOptions = null,
        HttpMessageHandler? terminalHandler = null,
        IUsageRecorder? usageRecorder = null)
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
            if (handler is not null || terminalHandler is not null || retryPolicy is not null ||
                authorizationContext is not null || hostOptions is not null || usageRecorder is not null)
            {
                builder.ConfigureTestServices(services =>
                {
                    if (retryPolicy is not null || hostOptions is not null)
                    {
                        services.RemoveAll<OpenAIClientOptions>();
                        services.AddSingleton(hostOptions ?? new OpenAIClientOptions
                        {
                            RetryPolicy = retryPolicy
                        });
                    }

                    if (authorizationContext is not null)
                    {
                        services.RemoveAll<IProviderRequestAuthorizationContext>();
                        services.RemoveAll<IBudgetProviderRequestAuthorizationContext>();
                        services.AddSingleton(authorizationContext);
                        services.AddSingleton<IBudgetProviderRequestAuthorizationContext>(sp =>
                            (IBudgetProviderRequestAuthorizationContext)
                                sp.GetRequiredService<IProviderRequestAuthorizationContext>());
                    }

                    if (usageRecorder is not null)
                    {
                        services.RemoveAll<IUsageRecorder>();
                        services.AddSingleton(usageRecorder);
                    }

                    if (terminalHandler is not null || handler is not null)
                    {
                        SyntheticIntegrationTestHost.RegisterTerminalHandler(
                            services,
                            terminalHandler ?? handler!);
                    }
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

    [Fact]
    public async Task GATE_COMP_001_DirectProviderAccessIsRejected()
    {
        var handler = Responses(
            SyntheticOpenAIResponses.Completion());

        await using var factory = CreateFactory(handler);

        var provider = factory.Services
            .GetRequiredKeyedService<
                OpenAIProcessingTierChatClient>("SRE");

        var exception = await Record.ExceptionAsync(() =>
            provider.GetResponseAsync(
                [new ChatMessage(
                ChatRole.User,
                "Unauthorized synthetic request")],
                cancellationToken:
                    TestContext.Current.CancellationToken));

        Assert.NotNull(exception);
        var rejection = FindException<ProviderRequestRejectedException>(exception);
        Assert.NotNull(rejection);
        Assert.Equal("Missing or unavailable request authorization.", rejection.Reason);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task GATE_COMP_002_NativeSdkIsNotExposed()
    {
        await using var factory = CreateFactory();

        var client = factory.Services
            .GetRequiredKeyedService<IChatClient>("SRE");

        Assert.Null(
            client.GetService(typeof(OpenAI.Chat.ChatClient)));
    }

    [Fact]
    public async Task GATE_COMP_003_DirectStreamingAccessIsRejected()
    {
        var handler = new SyntheticOpenAIResponseHandler(
            [(SyntheticOpenAIResponses.Stream(),
          "text/event-stream")]);

        await using var factory = CreateFactory(handler);

        var provider = factory.Services
            .GetRequiredKeyedService<
                OpenAIProcessingTierChatClient>("SRE");

        var exception = await Record.ExceptionAsync(async () =>
        {
            await foreach (var update in
                provider.GetStreamingResponseAsync(
                    [new ChatMessage(
                    ChatRole.User,
                    "Unauthorized streaming request")],
                    cancellationToken:
                        TestContext.Current.CancellationToken))
            {
                Assert.NotNull(update);
            }
        });

        Assert.NotNull(exception);
        var rejection = FindException<ProviderRequestRejectedException>(exception);
        Assert.NotNull(rejection);
        Assert.Equal("Missing or unavailable request authorization.", rejection.Reason);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public void GATE_R1_018_HostReplacementTransportIsRejected()
    {
        var terminal = Responses(SyntheticOpenAIResponses.Completion());
        var replacementTerminal = new ExternalProviderRequestGuard();
        using var replacementClient = new HttpClient(replacementTerminal);
        var hostOptions = new OpenAIClientOptions
        {
            Transport = new HttpClientPipelineTransport(replacementClient)
        };
        using var factory = CreateFactory(terminal, hostOptions: hostOptions);

        var exception = Record.Exception(() =>
            factory.Services.GetRequiredKeyedService<OpenAIProcessingTierChatClient>("SRE"));

        Assert.NotNull(exception);
        var rejection = FindException<ProviderRequestRejectedException>(exception);
        Assert.NotNull(rejection);
        Assert.Equal("Replacing the mandatory provider transport is forbidden.", rejection.Reason);
        Assert.Empty(terminal.Requests);
        Assert.Equal(0, replacementTerminal.RequestCount);
    }

    [Fact]
    public void GATE_R1_019_HostAlternateEndpointIsRejected()
    {
        var terminal = Responses(SyntheticOpenAIResponses.Completion());
        using var factory = CreateFactory(
            terminal,
            hostOptions: new OpenAIClientOptions
            {
                Endpoint = new Uri("https://alternate.example/v1")
            });

        var exception = Record.Exception(() =>
            factory.Services.GetRequiredKeyedService<OpenAIProcessingTierChatClient>("SRE"));

        Assert.NotNull(exception);
        var rejection = FindException<ProviderRequestRejectedException>(exception);
        Assert.NotNull(rejection);
        Assert.Equal("Replacing the approved provider endpoint is forbidden.", rejection.Reason);
        Assert.Empty(terminal.Requests);
    }

    [Fact]
    public async Task GATE_R1_019_CanonicalHostEndpointUsesTheMandatoryGate()
    {
        var terminal = Responses(SyntheticOpenAIResponses.Completion());
        using var factory = CreateFactory(
            terminal,
            hostOptions: new OpenAIClientOptions
            {
                Endpoint = new Uri("https://api.openai.com/v1")
            });
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("SRE");

        await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic request")],
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Single(terminal.Requests);
    }

    [Fact]
    public void GATE_R1_020_SdkDefaultOptionGettersAreUnset()
    {
        var options = new OpenAIClientOptions();

        Assert.Null(options.Transport);
        Assert.Null(options.Endpoint);
    }

    [Fact]
    public async Task GATE_R1_020_RawSdkClientUsingConfiguredGateRejectsWithoutAuthorization()
    {
        var terminal = Responses(SyntheticOpenAIResponses.Completion());
        using var factory = CreateFactory(terminal);
        var transport = factory.Services.GetRequiredService<OpenAITransportFactory>().CreateTransport();
        var native = new OpenAI.Chat.ChatClient(
                "gpt-6-luna",
                new ApiKeyCredential("synthetic-test-key"),
                new OpenAIClientOptions
                {
                    Endpoint = new Uri("https://api.openai.com/v1"),
                    RetryPolicy = new ClientRetryPolicy(0),
                    Transport = transport
                })
            .AsIChatClient();

        var exception = await Record.ExceptionAsync(() =>
            native.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "Synthetic unauthorized request")],
                cancellationToken: TestContext.Current.CancellationToken));

        Assert.NotNull(exception);
        var rejection = FindException<ProviderRequestRejectedException>(exception);
        Assert.NotNull(rejection);
        Assert.Equal("Missing or unavailable request authorization.", rejection.Reason);
        Assert.Empty(terminal.Requests);
    }

    [Fact]
    public async Task GATE_R1_021_NativeSdkChatClientIsNotRegisteredDirectly()
    {
        using var factory = CreateFactory();

        Assert.Null(factory.Services.GetService<OpenAI.Chat.ChatClient>());
        foreach (var role in new[] { "CTO", "SRE", "SoftwareEngineer", "QAEngineer" })
        {
            Assert.IsType<UsageTrackingChatClient>(
                factory.Services.GetRequiredKeyedService<IChatClient>(role));
        }
    }

    [Fact]
    public async Task GATE_R1_022_NativePolicyServicesAreNotExposedByApplicationChatDiscovery()
    {
        using var factory = CreateFactory();
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("SRE");

        Assert.Null(client.GetService(typeof(OpenAIRequestValidator)));
        Assert.Null(client.GetService(typeof(OpenAIClientOptions)));
        Assert.Null(client.GetService(typeof(OpenAI.Chat.ChatClient)));
    }

    [Fact]
    public async Task GATE_R1_028_AuthorizationRequestIdMatchesUsageRecord()
    {
        var terminal = Responses(SyntheticOpenAIResponses.Completion());
        var authorization = new RecordingAuthorizationContext();
        using var factory = CreateFactory(terminal, authorizationContext: authorization);
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("SRE");

        await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic request")],
            cancellationToken: TestContext.Current.CancellationToken);

        var issued = Assert.Single(authorization.Issued);
        Assert.Single(authorization.Consumed);
        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Equal(issued.RequestId, record.RequestId);
        Assert.Equal("SRE", record.AgentName);
        Assert.Equal("OpenAI", record.Provider);
        Assert.Equal("gpt-6-luna", record.RequestedModel);
        Assert.Equal("Standard", record.RequestedProcessingTier);
        Assert.False(record.IsStreaming);
        Assert.Equal(UsageExecutionStatus.Completed, record.Status);
        Assert.Null(authorization.Current);
    }

    [Fact]
    public async Task GATE_R1_029_AuthorizationExecutionAndAssignmentMatchUsageRecord()
    {
        var terminal = Responses(SyntheticOpenAIResponses.Completion());
        var authorization = new RecordingAuthorizationContext();
        using var factory = CreateFactory(terminal, authorizationContext: authorization);
        var executionId = Guid.NewGuid();
        var assignmentId = Guid.NewGuid();
        using var executionScope = factory.Services.GetRequiredService<UsageExecutionContext>()
            .BeginScope(executionId, assignmentId);
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("SRE");

        await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic request")],
            cancellationToken: TestContext.Current.CancellationToken);

        var issued = Assert.Single(authorization.Issued);
        var consumed = Assert.Single(authorization.Consumed);
        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Equal(executionId, issued.ExecutionId);
        Assert.Equal(assignmentId, issued.AssignmentId);
        Assert.Equal(issued, consumed);
        Assert.Equal(executionId, record.ExecutionId);
        Assert.Equal(assignmentId, record.AssignmentId);
        Assert.Equal(issued.RequestId, record.RequestId);
    }

    [Fact]
    public async Task GATE_R1_030_GateRejectionRecordsFailedUsageWithUnknownTokens()
    {
        var terminal = Responses(SyntheticOpenAIResponses.Completion());
        var authorization = new RecordingAuthorizationContext
        {
            CurrentTransform = value => value with { Model = "unauthorized-model" }
        };
        using var factory = CreateFactory(terminal, authorizationContext: authorization);
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("SRE");

        var exception = await Record.ExceptionAsync(() =>
            client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "Synthetic request")],
                cancellationToken: TestContext.Current.CancellationToken));

        Assert.NotNull(exception);
        var rejection = FindException<ProviderRequestRejectedException>(exception);
        Assert.NotNull(rejection);
        Assert.Equal("Model exceeds trusted request policy.", rejection.Reason);
        Assert.Empty(terminal.Requests);
        Assert.Empty(authorization.Consumed);
        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Equal(UsageExecutionStatus.Failed, record.Status);
        Assert.Equal(exception.GetType().Name, record.ErrorType);
        Assert.Null(record.InputTokens);
        Assert.Null(record.OutputTokens);
        Assert.Null(record.TotalTokens);
        Assert.Null(record.CachedInputTokens);
    }

    [Fact]
    public async Task GATE_R1_031_StreamingAuthorizationIsIssuedAndConsumedExactlyOnce()
    {
        var terminal = new SyntheticOpenAIResponseHandler(
            [(SyntheticOpenAIResponses.Stream(), "text/event-stream")]);
        var authorization = new RecordingAuthorizationContext();
        using var factory = CreateFactory(terminal, authorizationContext: authorization);
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("SRE");

        await foreach (var update in client.GetStreamingResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic request")],
            cancellationToken: TestContext.Current.CancellationToken))
        {
            Assert.NotNull(update);
        }

        var issued = Assert.Single(authorization.Issued);
        Assert.Single(authorization.Consumed);
        Assert.True(issued.IsStreaming);
        Assert.Single(terminal.Requests);
        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Equal(issued.RequestId, record.RequestId);
        Assert.True(record.IsStreaming);
        Assert.Equal(UsageExecutionStatus.Completed, record.Status);
    }

    [Fact]
    public async Task GATE_R1_032_AuthorizationIsUnavailableBetweenStreamUpdates()
    {
        var terminal = new SyntheticOpenAIResponseHandler(
            [(SyntheticOpenAIResponses.Stream(), "text/event-stream")]);
        var authorization = new RecordingAuthorizationContext();
        using var factory = CreateFactory(terminal, authorizationContext: authorization);
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("SRE");
        var updateCount = 0;

        await foreach (var update in client.GetStreamingResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic request")],
            cancellationToken: TestContext.Current.CancellationToken))
        {
            Assert.NotNull(update);
            updateCount++;
            Assert.Null(authorization.Current);
            Assert.Single(authorization.Issued);
            Assert.Single(authorization.Consumed);
        }

        Assert.True(updateCount >= 2);
        Assert.Single(terminal.Requests);
    }

    [Fact]
    public async Task GATE_R1_033_EarlyStreamDisposalRecordsIncompleteUsage()
    {
        var terminal = new SyntheticOpenAIResponseHandler(
            [(SyntheticOpenAIResponses.Stream(), "text/event-stream")]);
        var authorization = new RecordingAuthorizationContext();
        using var factory = CreateFactory(terminal, authorizationContext: authorization);
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("SRE");
        var enumerator = client.GetStreamingResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic request")],
            cancellationToken: TestContext.Current.CancellationToken)
            .GetAsyncEnumerator(TestContext.Current.CancellationToken);

        Assert.True(await enumerator.MoveNextAsync());
        Assert.Null(authorization.Current);
        await enumerator.DisposeAsync();

        var issued = Assert.Single(authorization.Issued);
        Assert.Single(authorization.Consumed);
        Assert.Null(authorization.Current);
        Assert.Single(terminal.Requests);
        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Equal(issued.RequestId, record.RequestId);
        Assert.Equal(UsageExecutionStatus.Incomplete, record.Status);
        Assert.Null(record.InputTokens);
        Assert.Null(record.OutputTokens);
        Assert.Null(record.TotalTokens);
        Assert.Null(record.CachedInputTokens);
    }

    [Fact]
    public async Task GATE_R1_034_StreamingCancellationPreservesCancellationStatus()
    {
        var terminal = new SyntheticOpenAIResponseHandler([]);
        var authorization = new RecordingAuthorizationContext();
        using var factory = CreateFactory(terminal, authorizationContext: authorization);
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("SRE");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var exception = await Record.ExceptionAsync(async () =>
        {
            await foreach (var update in client.GetStreamingResponseAsync(
                [new ChatMessage(ChatRole.User, "Synthetic request")],
                cancellationToken: cancellation.Token))
            {
                Assert.NotNull(update);
            }
        });

        var cancellationException = Assert.IsAssignableFrom<OperationCanceledException>(exception);
        Assert.Empty(terminal.Requests);
        Assert.Single(authorization.Issued);
        Assert.Empty(authorization.Consumed);
        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Equal(UsageExecutionStatus.Cancelled, record.Status);
        Assert.Equal(cancellationException.GetType().Name, record.ErrorType);
        Assert.Null(record.InputTokens);
        Assert.Null(record.OutputTokens);
        Assert.Null(authorization.Current);
    }

    [Fact]
    public async Task GATE_R1_035_StreamingGateRejectionRemainsPrimaryException()
    {
        var terminal = new SyntheticOpenAIResponseHandler(
            [(SyntheticOpenAIResponses.Stream(), "text/event-stream")]);
        var authorization = new RecordingAuthorizationContext
        {
            CurrentTransform = value => value with { Model = "unauthorized-model" }
        };
        var recorder = new RecordingFailingUsageRecorder();
        using var factory = CreateFactory(
            terminal,
            authorizationContext: authorization,
            usageRecorder: recorder);
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("SRE");

        var exception = await Record.ExceptionAsync(async () =>
        {
            await foreach (var update in client.GetStreamingResponseAsync(
                [new ChatMessage(ChatRole.User, "Synthetic request")],
                cancellationToken: TestContext.Current.CancellationToken))
            {
                Assert.NotNull(update);
            }
        });

        Assert.NotNull(exception);
        var rejection = FindException<ProviderRequestRejectedException>(exception);
        Assert.NotNull(rejection);
        Assert.Equal("Model exceeds trusted request policy.", rejection.Reason);
        Assert.Empty(terminal.Requests);
        var record = Assert.Single(recorder.GetRecords());
        Assert.Equal(UsageExecutionStatus.Failed, record.Status);
        Assert.Equal(exception.GetType().Name, record.ErrorType);
        Assert.Null(record.InputTokens);
        Assert.Null(record.OutputTokens);
    }

    [Fact]
    public void GATE_R1_036_ProductionTerminalHandlerDisablesRedirectsCookiesAndProxy()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IProviderRequestAuthorizationContext>(
            new ProviderRequestAuthorizationContext(
                    TimeProvider.System,
                    SyntheticRequestPolicy.CreateEvaluator(
                        TimeProvider.System)));
        services.AddSingleton<IProviderRequestPolicyEvaluator>(
            SyntheticRequestPolicy.CreateEvaluator(TimeProvider.System));
        services.AddSingleton<OpenAIRequestValidator>();
        services.AddOpenAIProviderClients(
            ["SRE"],
            _ => new OpenAIProviderSettings("gpt-6-luna", "synthetic-test-key"));
        using var serviceProvider = services.BuildServiceProvider();
        var handler = Assert.IsType<SocketsHttpHandler>(
            serviceProvider.GetRequiredService<HttpMessageHandler>());

        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
        Assert.False(handler.UseProxy);
    }

    [Fact]
    public async Task GATE_R1_037_SyntheticRedirectResponseDoesNotSendAgain()
    {
        var terminal = new SyntheticRedirectHandler();
        var authorization = new RecordingAuthorizationContext();
        using var factory = CreateFactory(
            authorizationContext: authorization,
            terminalHandler: terminal);
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("SRE");

        var exception = await Record.ExceptionAsync(() =>
            client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "Synthetic request")],
                cancellationToken: TestContext.Current.CancellationToken));

        Assert.IsType<ClientResultException>(exception);
        Assert.Equal(1, terminal.RequestCount);
        Assert.Equal(new Uri("https://redirect.invalid/"), terminal.Location);
        Assert.Single(authorization.Issued);
        Assert.Single(authorization.Consumed);
        Assert.Null(authorization.Current);
    }

    [Fact]
    public async Task GATE_R2_007_ApplicationAcceptsAutomaticToolChoice()
    {
        var terminal = Responses(
            SyntheticOpenAIResponses.Completion());

        var authorization =
            new RecordingAuthorizationContext();

        using var factory = CreateFactory(
            terminal,
            authorizationContext: authorization);

        var client = factory.Services
            .GetRequiredKeyedService<IChatClient>("SRE");

        var tool = AIFunctionFactory.Create(
            () => "Synthetic tool result",
            "synthetic_tool");

        await client.GetResponseAsync(
            [new ChatMessage(
            ChatRole.User,
            "Synthetic request")],
            new ChatOptions
            {
                Tools = [tool],
                ToolMode = ChatToolMode.Auto
            },
            TestContext.Current.CancellationToken);

        var body = Assert.Single(terminal.Requests);

        using var document =
            System.Text.Json.JsonDocument.Parse(body);

        var root = document.RootElement;

        if (root.TryGetProperty(
            "tool_choice", out var choice))
        {
            Assert.Equal(
                System.Text.Json.JsonValueKind.String,
                choice.ValueKind);

            Assert.Equal("auto", choice.GetString());
        }

        var issued = Assert.Single(authorization.Issued);

        var consumed = Assert.Single(
            authorization.Consumed);

        Assert.Equal(issued, consumed);

        var record = Assert.Single(
            factory.Services
                .GetRequiredService<IUsageRecorder>()
                .GetRecords());

        Assert.Equal(issued.RequestId, record.RequestId);
        Assert.Equal(UsageExecutionStatus.Completed, record.Status);
        Assert.Null(authorization.Current);
    }

    [Fact]
    public async Task GATE_R2_008_ApplicationRejectsUndeclaredFunctionChoice()
    {
        var terminal = Responses(
            SyntheticOpenAIResponses.Completion());

        var authorization =
            new RecordingAuthorizationContext();

        using var factory = CreateFactory(
            terminal,
            authorizationContext: authorization);

        var executionId = Guid.NewGuid();
        var assignmentId = Guid.NewGuid();

        using var executionScope = factory.Services
            .GetRequiredService<UsageExecutionContext>()
            .BeginScope(executionId, assignmentId);

        var client = factory.Services
            .GetRequiredKeyedService<IChatClient>("SRE");

        var tool = AIFunctionFactory.Create(
            () => "Synthetic tool result",
            "synthetic_tool");

        var exception = await Record.ExceptionAsync(() =>
            client.GetResponseAsync(
                [new ChatMessage(
                ChatRole.User,
                "Synthetic request")],
                new ChatOptions
                {
                    Tools = [tool],
                    ToolMode = ChatToolMode.RequireSpecific(
                        "unknown_tool")
                },
                TestContext.Current.CancellationToken));

        Assert.NotNull(exception);

        var rejection =
            FindException<ProviderRequestRejectedException>(
                exception);

        Assert.NotNull(rejection);

        Assert.Equal(
            "Selected function tool is not declared.",
            rejection.Reason);

        Assert.Empty(terminal.Requests);
        Assert.Empty(authorization.Consumed);

        var issued = Assert.Single(
            authorization.Issued);

        var record = Assert.Single(
            factory.Services
                .GetRequiredService<IUsageRecorder>()
                .GetRecords());

        Assert.Equal(issued.RequestId, record.RequestId);
        Assert.Equal(executionId, issued.ExecutionId);
        Assert.Equal(assignmentId, issued.AssignmentId);

        Assert.Equal(executionId, record.ExecutionId);
        Assert.Equal(assignmentId, record.AssignmentId);

        Assert.Equal("SRE", record.AgentName);
        Assert.Equal("OpenAI", record.Provider);
        Assert.Equal("gpt-6-luna", record.RequestedModel);
        Assert.Equal("Standard", record.RequestedProcessingTier);

        Assert.Equal(UsageExecutionStatus.Failed, record.Status);
        Assert.Equal(exception.GetType().Name, record.ErrorType);

        Assert.Null(record.InputTokens);
        Assert.Null(record.OutputTokens);
        Assert.Null(record.TotalTokens);
        Assert.Null(record.CachedInputTokens);

        Assert.False(record.HasUsageData);
        Assert.False(record.HasCompleteTokenCounts);

        Assert.Null(authorization.Current);
    }

    private static TException? FindException<TException>(Exception? exception)
        where TException : Exception
    {
        while (exception is not null)
        {
            if (exception is TException expected)
            {
                return expected;
            }

            exception = exception.InnerException;
        }

        return null;
    }

    private sealed class RecordingAuthorizationContext : IBudgetProviderRequestAuthorizationContext
    {
        private readonly ProviderRequestAuthorizationContext _inner =
            new(
                TimeProvider.System,
                SyntheticRequestPolicy.CreateEvaluator(
                    TimeProvider.System));

        public ConcurrentQueue<ProviderRequestAuthorization> Issued { get; } = new();
        public ConcurrentQueue<ProviderRequestAuthorization> Consumed { get; } = new();
        public Func<ProviderRequestAuthorization, ProviderRequestAuthorization>? CurrentTransform { get; init; }

        public ProviderRequestAuthorization? Current
        {
            get
            {
                var current = _inner.Current;
                return current is null ? null : CurrentTransform?.Invoke(current) ?? current;
            }
        }

        public IDisposable BeginScope(ProviderRequestAuthorization authorization)
        {
            Issued.Enqueue(authorization);
            return _inner.BeginScope(authorization);
        }

        public bool TryConsume(Guid requestId) =>
            _inner.TryConsume(requestId);

        public bool TryBindReservation(Guid requestId, BudgetReservationHandle owner) =>
            _inner.TryBindReservation(requestId, owner);

        public bool TryConsume(
            Guid requestId,
            BudgetReservationHandle owner,
            out AuthorizationConsumptionEvidence? evidence)
        {
            var current = _inner.Current;
            var consumed = _inner.TryConsume(requestId, owner, out evidence);
            if (consumed && current is not null)
            {
                Consumed.Enqueue(current);
            }

            return consumed;
        }

        public bool TryAuthorizeFirstDispatch(
            Guid requestId,
            BudgetReservationHandle owner,
            Func<DispatchAuthorizationResult> authorize,
            out DispatchAuthorizationResult? result) =>
            _inner.TryAuthorizeFirstDispatch(requestId, owner, authorize, out result);
    }

    private sealed class RecordingFailingUsageRecorder : IUsageRecorder
    {
        private readonly ConcurrentQueue<TokenUsageRecord> _records = new();

        public void Record(TokenUsageRecord record)
        {
            _records.Enqueue(record);
            throw new InvalidOperationException("Synthetic recording failure.");
        }

        public IReadOnlyList<TokenUsageRecord> GetRecords() => _records.ToArray();

        public IReadOnlyList<TokenUsageRecord> GetRecords(Guid executionId) =>
            _records.Where(record => record.ExecutionId == executionId).ToArray();
    }

    private sealed class SyntheticRedirectHandler : HttpMessageHandler
    {
        public int RequestCount { get; private set; }
        public Uri? Location { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RequestCount++;
            Location = new Uri("https://redirect.invalid/");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect)
            {
                Headers = { Location = Location }
            });
        }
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
