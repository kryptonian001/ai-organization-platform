using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Agents.AI;
using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Financial;
using Organization.Contracts.Usage;
using Agents.WebAPI.Configuration;
using Organization.Application.Exceptions;
using Xunit;

namespace AgentEvaluationTests.Financial.PricingMetadata;

public sealed class BillingMetadataApplicationAcceptanceTests
{
    private static WebApplicationFactory<Program> CreateFactory(
        SyntheticOpenAIBillingTransport transport)
    {
        var settings = SyntheticIntegrationTestHost.CreateSettings();
        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");
                builder.ConfigureAppConfiguration((_, configuration) =>
                {
                    configuration.Sources.Clear();
                    configuration.AddInMemoryCollection(settings);
                });
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<HttpMessageHandler>();
                    services.AddSingleton<HttpMessageHandler>(transport);
                    SyntheticIntegrationTestHost.RegisterTerminalHandler(services, transport);
                    SyntheticIntegrationTestHost.RegisterSyntheticInputTokenBoundCalculator(services);
                });
            });
    }

    [Theory]
    [InlineData("CTO")]
    [InlineData("SRE")]
    [InlineData("SoftwareEngineer")]
    [InlineData("QAEngineer")]
    public async Task META_056_through_059_ActualRoleClientPreservesUsageAndUnknownMetadata(string role)
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueJson(OpenAIBillingResponseFixtures.CompleteUsageFixture(), requestId: "req_application_role");
        await using var factory = CreateFactory(transport);

        var client = factory.Services.GetRequiredKeyedService<IChatClient>(role);
        var context = factory.Services.GetRequiredService<UsageExecutionContext>();

        using (context.BeginScope(Guid.NewGuid(), Guid.NewGuid()))
        {
            var response = await client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "Synthetic application metadata")],
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal("gpt-6-luna", response.ModelId);
            Assert.NotNull(response.Usage);
            Assert.Equal(10_000, response.Usage.InputTokenCount);
            Assert.Equal(1_000, response.Usage.OutputTokenCount);
            Assert.Equal(11_000, response.Usage.TotalTokenCount);
            Assert.Equal(4_000, response.Usage.CachedInputTokenCount);
            Assert.Equal(300, response.Usage.ReasoningTokenCount);
        }

        var recorder = factory.Services.GetRequiredService<IUsageRecorder>();
        var record = Assert.Single(recorder.GetRecords());
        Assert.Equal(10_000, record.InputTokens);
        Assert.Equal(1_000, record.OutputTokens);
        Assert.Equal(11_000, record.TotalTokens);
        Assert.Equal(4_000, record.CachedInputTokens);
        Assert.Equal(Organization.Contracts.Financial.ProcessingTiers.Standard, record.ActualProcessingTier);
        Assert.True(record.HasUsageData);
    }

    [Fact]
    public async Task META_063_CancellationBeforeTerminalTransmissionRecordsCancelledUnknownUsage()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueJson(OpenAIBillingResponseFixtures.CompleteUsageFixture());
        await using var factory = CreateFactory(transport);

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        cancellation.Cancel();

        var client = factory.Services.GetRequiredKeyedService<IChatClient>("CTO");
        var exception = await Record.ExceptionAsync(() => client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic cancelled provider request")],
            cancellationToken: cancellation.Token));

        Assert.IsAssignableFrom<OperationCanceledException>(exception);
        Assert.Equal(0, transport.SendCount);
        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Equal(UsageExecutionStatus.Cancelled, record.Status);
        Assert.False(record.HasUsageData);
    }

    [Fact]
    public async Task META_066_through_068_UnauthorizedModelAndGatewayNeverReachTerminalTransport()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        await using var factory = CreateFactory(transport);

        var client = factory.Services.GetRequiredKeyedService<IChatClient>("CTO");
        var exception = await Record.ExceptionAsync(() => client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic unauthorized model override")],
            new ChatOptions { ModelId = "gpt-4o" },
            TestContext.Current.CancellationToken));

        Assert.IsAssignableFrom<InvalidOperationException>(exception);
        Assert.Equal(0, transport.SendCount);

        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.False(record.HasUsageData);
        Assert.Equal(UsageExecutionStatus.Failed, record.Status);

        var runtime = factory.Services.GetRequiredService<OpenAIRuntimeSettings>();
        Assert.Equal("gpt-6-luna", runtime.Model);
        Assert.Equal(Organization.Contracts.Financial.ProcessingTiers.Standard, runtime.ProcessingTier);
    }

    [Fact]
    public async Task META_060_through_061_RealMAFToolLoopCorrelatesTwoProviderRequests()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueJson(SyntheticOpenAIResponses.ToolCall(), requestId: "req_tool_1");
        transport.EnqueueJson(SyntheticOpenAIResponses.Completion(), requestId: "req_tool_2");
        await using var factory = CreateFactory(transport);

        var calls = 0;
        var tool = AIFunctionFactory.Create(
            () =>
            {
                calls++;
                return "Synthetic tool result";
            },
            "synthetic_tool");

        var agent = new ChatClientAgent(
            factory.Services.GetRequiredKeyedService<IChatClient>("SRE"),
            new ChatClientAgentOptions
            {
                Name = "SRE",
                ChatOptions = new ChatOptions { Tools = [tool] }
            });

        var response = await agent.RunAsync(
            "Use the synthetic tool",
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains("Synthetic response", response.Text);
        Assert.Equal(1, calls);
        Assert.Equal(2, transport.SendCount);

        var recorder = factory.Services.GetRequiredService<IUsageRecorder>();
        var records = recorder.GetRecords();
        Assert.Equal(2, records.Count);
        Assert.Equal(2, records.Select(record => record.RequestId).Distinct().Count());
        Assert.All(records, record =>
        {
            Assert.True(record.HasUsageData);
            Assert.Equal(1000, record.InputTokens);
            Assert.Equal(500, record.OutputTokens);
            Assert.Equal(1500, record.TotalTokens);
        });
    }

    [Fact]
    public async Task META_062_through_069_FailureGatewayAndActivationInterlockRemainUnknownAndEffective()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueJson("{\"error\":{\"message\":\"Synthetic provider failure\"}}", System.Net.HttpStatusCode.InternalServerError);
        await using var factory = CreateFactory(transport);

        var client = factory.Services.GetRequiredKeyedService<IChatClient>("CTO");
        var exception = await Record.ExceptionAsync(() => client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic provider failure")],
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.NotNull(exception);
        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Null(record.InputTokens);
        Assert.Null(record.OutputTokens);
        Assert.Null(record.TotalTokens);
        Assert.Null(record.CachedInputTokens);
        Assert.False(record.HasUsageData);
        Assert.Equal(UsageExecutionStatus.Failed, record.Status);

        var services = factory.Services;
        var runtimeSettings = services.GetRequiredService<OpenAIRuntimeSettings>();
        Assert.Equal("gpt-6-luna", runtimeSettings.Model);
        Assert.Equal(Organization.Contracts.Financial.ProcessingTiers.Standard, runtimeSettings.ProcessingTier);
    }
}
