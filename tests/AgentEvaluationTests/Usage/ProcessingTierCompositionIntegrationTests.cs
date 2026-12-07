using System.ClientModel.Primitives;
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
using Xunit;

namespace AgentEvaluationTests.Usage;

public sealed class ProcessingTierCompositionIntegrationTests
{
    private static WebApplicationFactory<Program> CreateFactory(
        SyntheticOpenAIResponseHandler? handler = null,
        IReadOnlyDictionary<string, string?>? overrides = null,
        ExternalProviderRequestGuard? requestGuard = null)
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
                        Transport = new HttpClientPipelineTransport(new HttpClient(handler, disposeHandler: false))
                    });
                });
            }
        });
    }

    private static SyntheticOpenAIResponseHandler Responses(params string[] bodies) =>
        new(bodies.Select(body => (body, "application/json")));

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
        OpenAIProcessingTierTests.AssertRequest(Assert.Single(handler.Requests), false);
        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Equal(role, record.AgentName);
        Assert.Equal(ProcessingTiers.Standard, record.RequestedProcessingTier);
        Assert.Equal(ProcessingTiers.Standard, record.ActualProcessingTier);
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
        OpenAIProcessingTierTests.AssertRequest(Assert.Single(handler.Requests), false);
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
        Assert.All(handler.Requests, request => OpenAIProcessingTierTests.AssertRequest(request, false));
        Assert.Equal(2, factory.Services.GetRequiredService<IUsageRecorder>().GetRecords().Count);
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
        Assert.All(handler.Requests, request => OpenAIProcessingTierTests.AssertRequest(request, true));
        var records = factory.Services.GetRequiredService<IUsageRecorder>().GetRecords();
        Assert.Equal(new[] { "SRE", "SoftwareEngineer", "QAEngineer", "CTO" }, records.Select(r => r.AgentName));
        Assert.All(records, record => Assert.Equal(ProcessingTiers.Standard, record.ActualProcessingTier));
    }
}
