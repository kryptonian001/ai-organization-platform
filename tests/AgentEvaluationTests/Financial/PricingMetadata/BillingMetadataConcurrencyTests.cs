using System.Net;
using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using AI.OpenAI.Middleware;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Organization.Contracts.Usage;
using Organization.Application.Interfaces.Usage;
using Organization.Infrastructure.Usage;
using System.ClientModel;
using System.ClientModel.Primitives;
using OpenAI;
using OpenAI.Chat;
using Xunit;

#pragma warning disable OPENAI001

namespace AgentEvaluationTests.Financial.PricingMetadata;

public sealed class BillingMetadataConcurrencyTests
{
    private static IChatClient CreateClient(SyntheticOpenAIBillingTransport transport)
    {
        var http = new HttpClient(transport);
        var native = new ChatClient(
            "gpt-6-luna",
            new ApiKeyCredential("synthetic-test-key"),
            new OpenAIClientOptions
            {
                RetryPolicy = new ClientRetryPolicy(0),
                Transport = new HttpClientPipelineTransport(http)
            });

        return native.AsIChatClient();
    }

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
                    SyntheticIntegrationTestHost.RegisterSyntheticPricingScheduleValidator(services);
                    services.RemoveAll<HttpMessageHandler>();
                    services.AddSingleton<HttpMessageHandler>(transport);
                    SyntheticIntegrationTestHost.RegisterTerminalHandler(services, transport);
                    SyntheticIntegrationTestHost.RegisterSyntheticInputTokenBoundCalculator(services);
                });
            });
    }

    [Fact]
    public async Task R2_CONC_001_SameClientOverlappingRequestsRemainCorrelated()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.SetRequestSpecificResponseFactory((_, body, _) =>
            Task.FromResult(CreateSpecificResponse(body)));
        var recorder = new InMemoryUsageRecorder();
        var context = new UsageExecutionContext();
        using var client = new UsageTrackingChatClient(
            CreateClient(transport),
            recorder,
            context,
            "SRE",
            "OpenAI",
            "gpt-6-luna",
            requestedProcessingTier: "Standard");

        var taskA = client.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "marker-A")],
            cancellationToken: TestContext.Current.CancellationToken);
        var taskB = client.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "marker-B")],
            cancellationToken: TestContext.Current.CancellationToken);

        var responses = await Task.WhenAll(taskA, taskB);
        Assert.Equal(2, transport.SendCount);

        var responseA = responses[0];
        var responseB = responses[1];
        Assert.Equal(10_000, responseA.Usage?.InputTokenCount);
        Assert.Equal(1_000, responseA.Usage?.OutputTokenCount);
        Assert.Equal(20_000, responseB.Usage?.InputTokenCount);
        Assert.Equal(2_000, responseB.Usage?.OutputTokenCount);
        Assert.Equal(2, recorder.GetRecords().Count);
        Assert.Equal(2, recorder.GetRecords().Select(record => record.RequestId).Distinct().Count());
        Assert.Contains(recorder.GetRecords(), record => record.InputTokens == 10_000 && record.OutputTokens == 1_000);
        Assert.Contains(recorder.GetRecords(), record => record.InputTokens == 20_000 && record.OutputTokens == 2_000);
    }

    [Fact]
    public async Task R2_CONC_002_DifferentEmployeeClientsPreserveEmployeeAndUsage()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.SetRequestSpecificResponseFactory((_, body, _) =>
            Task.FromResult(CreateSpecificResponse(body)));
        await using var factory = CreateFactory(transport);

        var cto = factory.Services.GetRequiredKeyedService<IChatClient>("CTO");
        var sre = factory.Services.GetRequiredKeyedService<IChatClient>("SRE");

        var ctoTask = cto.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "marker-A")],
            cancellationToken: TestContext.Current.CancellationToken);
        var sreTask = sre.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "marker-B")],
            cancellationToken: TestContext.Current.CancellationToken);

        await Task.WhenAll(ctoTask, sreTask);
        var records = factory.Services.GetRequiredService<IUsageRecorder>().GetRecords();
        Assert.Equal(2, records.Count);
        Assert.Contains(records, record => record.AgentName == "CTO" && record.InputTokens == 10_000);
        Assert.Contains(records, record => record.AgentName == "SRE" && record.InputTokens == 20_000);
        Assert.Equal(2, records.Select(record => record.RequestId).Distinct().Count());
    }

    [Fact]
    public async Task R2_CONC_003_OutOfOrderCompletionKeepsMetadataSeparated()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        var releaseA = new SyntheticRequestCheckpoint();
        var enterA = new SyntheticRequestCheckpoint();
        var enterB = new SyntheticRequestCheckpoint();

        transport.SetRequestSpecificResponseFactory(async (_, body, cancellationToken) =>
        {
            if (body.Contains("marker-A", StringComparison.Ordinal))
            {
                await enterA.EnterAndWaitAsync(cancellationToken);
                await releaseA.WaitUntilReleasedAsync(cancellationToken);
            }
            else
            {
                await enterB.EnterAndWaitAsync(cancellationToken);
            }

            return CreateSpecificResponse(body);
        });

        using var client = CreateClient(transport);
        var taskA = client.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "marker-A")],
            cancellationToken: TestContext.Current.CancellationToken);
        await enterA.WaitUntilEnteredAsync(TestContext.Current.CancellationToken);
        enterA.Release();

        var taskB = client.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "marker-B")],
            cancellationToken: TestContext.Current.CancellationToken);
        await enterB.WaitUntilEnteredAsync(TestContext.Current.CancellationToken);
        enterB.Release();
        var responseB = await taskB;
        Assert.Equal(20_000, responseB.Usage?.InputTokenCount);

        releaseA.Release();
        var responseA = await taskA;
        Assert.Equal(10_000, responseA.Usage?.InputTokenCount);
    }

    [Fact]
    public async Task R2_CONC_004_ConcurrentStreamingRequestsAccumulateIndependently()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.SetRequestSpecificResponseFactory((_, body, _) =>
        {
            var isA = body.Contains("marker-A", StringComparison.Ordinal);
            var fixture = BuildStreamingUsageFixture(isA ? 10_000 : 20_000, isA ? 1_000 : 2_000);
            return Task.FromResult(new SyntheticBillingResponse(
                fixture,
                "text/event-stream",
                HttpStatusCode.OK,
                isA ? "req_concurrent_stream_a" : "req_concurrent_stream_b"));
        });

        using var client = CreateClient(transport);
        var taskA = CollectStreamingAsync(client, "marker-A");
        var taskB = CollectStreamingAsync(client, "marker-B");
        var usages = await Task.WhenAll(taskA, taskB);
        var usageA = usages[0];
        var usageB = usages[1];

        Assert.Equal(10_000, usageA.InputTokenCount);
        Assert.Equal(1_000, usageA.OutputTokenCount);
        Assert.Equal(20_000, usageB.InputTokenCount);
        Assert.Equal(2_000, usageB.OutputTokenCount);
    }

    [Fact]
    public async Task R2_CONC_005_OneFailedRequestDoesNotContaminateSuccess()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.SetRequestSpecificResponseFactory((_, body, _) =>
        {
            if (body.Contains("marker-failed", StringComparison.Ordinal))
            {
                return Task.FromResult(new SyntheticBillingResponse(
                    "{\"error\":{\"message\":\"synthetic failure\"}}",
                    "application/json",
                    HttpStatusCode.BadGateway,
                    "req_failed"));
            }

            return Task.FromResult(CreateSpecificResponse(body));
        });
        await using var factory = CreateFactory(transport);

        var client = factory.Services.GetRequiredKeyedService<IChatClient>("CTO");
        var failedTask = client.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "marker-failed")],
            cancellationToken: TestContext.Current.CancellationToken);
        var successTask = client.GetResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, "marker-B")],
            cancellationToken: TestContext.Current.CancellationToken);

        await Assert.ThrowsAnyAsync<Exception>(async () => await failedTask);
        var success = await successTask;
        Assert.Equal(20_000, success.Usage?.InputTokenCount);

        var records = factory.Services.GetRequiredService<IUsageRecorder>().GetRecords();
        Assert.Equal(2, records.Count);
        var failed = Assert.Single(records, record => record.Status == UsageExecutionStatus.Failed);
        Assert.False(failed.HasUsageData);
        var successful = Assert.Single(records, record => record.Status == UsageExecutionStatus.Completed);
        Assert.Equal(20_000, successful.InputTokens);
        Assert.Equal(2_000, successful.OutputTokens);
    }

    private static SyntheticBillingResponse CreateSpecificResponse(string body)
    {
        if (body.Contains("marker-A", StringComparison.Ordinal))
        {
            return new SyntheticBillingResponse(
                OpenAIBillingResponseFixtures.ConcurrentUsageFixture(
                    "marker-A", "req_concurrent_a", 10_000, 1_000, 11_000, 4_000, 300),
                "application/json",
                HttpStatusCode.OK,
                "req_concurrent_a");
        }

        if (body.Contains("marker-B", StringComparison.Ordinal))
        {
            return new SyntheticBillingResponse(
                OpenAIBillingResponseFixtures.ConcurrentUsageFixture(
                    "marker-B", "req_concurrent_b", 20_000, 2_000, 22_000, 8_000, 600),
                "application/json",
                HttpStatusCode.OK,
                "req_concurrent_b");
        }

        throw new InvalidOperationException("Unexpected concurrent synthetic request marker.");
    }

    private static string BuildStreamingUsageFixture(int input, int output)
    {
        var usage = new
        {
            prompt_tokens = input,
            completion_tokens = output,
            total_tokens = input + output,
            prompt_tokens_details = new { cached_tokens = input / 2 },
            completion_tokens_details = new { reasoning_tokens = input == 10_000 ? 300 : 600 }
        };
        var content = System.Text.Json.JsonSerializer.Serialize(new
        {
            id = "chatcmpl-concurrent-stream",
            @object = "chat.completion.chunk",
            created = 1767225600,
            model = "gpt-6-luna",
            choices = new[]
            {
                new
                {
                    index = 0,
                    delta = new { content = "stream" },
                    finish_reason = (string?)null
                }
            }
        });
        var usageJson = System.Text.Json.JsonSerializer.Serialize(new
        {
            id = "chatcmpl-concurrent-stream",
            @object = "chat.completion.chunk",
            created = 1767225600,
            model = "gpt-6-luna",
            choices = Array.Empty<object>(),
            usage
        });
        return $"data: {content}\n\ndata: {usageJson}\n\ndata: [DONE]\n\n";
    }

    private static async Task<UsageDetails> CollectStreamingAsync(IChatClient client, string marker)
    {
        UsageDetails? usage = null;
        await foreach (var update in client.GetStreamingResponseAsync(
            [new Microsoft.Extensions.AI.ChatMessage(ChatRole.User, marker)],
            cancellationToken: TestContext.Current.CancellationToken))
        {
            foreach (var content in update.Contents)
            {
                if (content is UsageContent usageContent)
                {
                    usage = usageContent.Details;
                }
            }
        }

        return Assert.IsAssignableFrom<UsageDetails>(usage);
    }
}
