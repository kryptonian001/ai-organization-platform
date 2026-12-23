using System.ClientModel;
using System.Net;
using System.Text;
using System.Text.Json;
using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using Agents.WebAPI.Extensions;
using AgentEvaluationTests.Infrastructure;
using AI.Ollama;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Usage;
using Organization.Application.Runtime;
using Organization.Application.Services.Runtime;
using Organization.Contracts.Models.Delegation;
using Organization.Contracts.Runtime;
using Organization.Contracts.Usage;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.WorkItems;
using Organization.Infrastructure.Runtime;
using Organization.Infrastructure.Usage;
using Xunit;

namespace AgentEvaluationTests.Usage;

public sealed class OllamaProviderIntegrationTests
{
    private static readonly string Operator = "local-human-operator";

    [Fact]
    public async Task RegisteredMafAgentCompletesAndReturnsStructuredOutput()
    {
        var structured = JsonSerializer.Serialize(new
        {
            finding = "Synthetic finding",
            approved = false
        });
        var replies = new Queue<HttpResponseMessage>(
        [
            Reply("Synthetic basic completion", 13, 7),
            Reply(structured, 19, 3)
        ]);
        var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(replies.Dequeue()));
        await using var services = CreateServices(terminal);
        var executionId = StartExecution(services,
            AdvisoryExecutionPurpose.Delegation);
        using var scope = BeginExecution(services, executionId,
            AdvisoryExecutionPurpose.Delegation);
        var agent = services.GetRequiredKeyedService<AIAgent>("CTO");

        var basic = await agent.RunAsync(
            "Return the synthetic completion.",
            cancellationToken: TestContext.Current.CancellationToken);
        var typed = await agent.RunAsync<StructuredFinding>(
            "Return the requested structured finding.",
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("Synthetic basic completion", basic.Text);
        Assert.NotNull(typed.Result);
        Assert.Equal("Synthetic finding", typed.Result.Finding);
        Assert.False(typed.Result.Approved);
        Assert.Equal(2, terminal.SendCount);
        var records = services.GetRequiredService<IUsageRecorder>()
            .GetRecords(executionId);
        Assert.Equal(2, records.Count);
        Assert.Equal(new long?[] { 13, 19 }, records.Select(record => record.InputTokens));
        Assert.All(records, record =>
        {
            Assert.Equal(OllamaPolicy.Provider, record.Provider);
            Assert.Equal(OllamaPolicy.Model, record.RequestedModel);
            Assert.Equal("synthetic-organization", record.OrganizationIdentity);
            Assert.Equal("synthetic-employee-cto", record.EmployeeIdentity);
            Assert.Equal("CTO", record.AgentName);
            Assert.Equal(executionId, record.ExecutionId);
            Assert.Null(record.AssignmentId);
            Assert.Equal(UsageExecutionStatus.Completed, record.Status);
        });
        Assert.All(terminal.Requests, request =>
        {
            Assert.Equal("POST", request.Method);
            Assert.Equal(OllamaPolicy.ChatCompletionEndpoint, request.Uri);
            using var json = JsonDocument.Parse(request.Body);
            Assert.Equal(OllamaPolicy.Model,
                json.RootElement.GetProperty("model").GetString());
        });
        using var structuredRequest = JsonDocument.Parse(terminal.Requests[1].Body);
        Assert.True(
            structuredRequest.RootElement.TryGetProperty("response_format", out _),
            "The structured-output contract must be present in the serialized request.");
    }

    [Fact]
    public async Task PreCancelledMafAgentDoesNotReachTheTerminalTransport()
    {
        var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        await using var services = CreateServices(terminal);
        var executionId = StartExecution(
            services,
            AdvisoryExecutionPurpose.Delegation);
        using var scope = BeginExecution(
            services,
            executionId,
            AdvisoryExecutionPurpose.Delegation);
        var agent = services.GetRequiredKeyedService<AIAgent>("CTO");
        using var source = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            agent.RunAsync(
                "This pre-cancelled call must never be dispatched.",
                cancellationToken: source.Token));

        Assert.Equal(0, terminal.SendCount);
    }

    [Fact]
    public async Task RegisteredMafFunctionLoopSendsTwoRequestsAndCorrelatesUsagePerCall()
    {
        var replies = new Queue<HttpResponseMessage>(
        [
            SyntheticOllamaResponses.ToolCall(),
            Reply("Synthetic tool result accepted", 31, 5)
        ]);
        var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(replies.Dequeue()));
        await using var services = CreateServices(terminal);
        var executionId = StartExecution(services,
            AdvisoryExecutionPurpose.Delegation);
        using var scope = BeginExecution(services, executionId,
            AdvisoryExecutionPurpose.Delegation);
        var toolCalls = 0;
        var tool = AIFunctionFactory.Create(() =>
        {
            Interlocked.Increment(ref toolCalls);
            return "Synthetic tool result";
        }, "SyntheticTool");
        var agent = new ChatClientAgent(
            services.GetRequiredKeyedService<IChatClient>("CTO"),
            new ChatClientAgentOptions
            {
                Name = "CTO",
                ChatOptions = new ChatOptions { Tools = [tool] }
            });

        var response = await agent.RunAsync(
            "Use the synthetic tool and report its result.",
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains("Synthetic tool result accepted", response.Text,
            StringComparison.Ordinal);
        Assert.Equal(1, toolCalls);
        Assert.Equal(2, terminal.SendCount);
        var records = services.GetRequiredService<IUsageRecorder>()
            .GetRecords(executionId);
        Assert.Equal(2, records.Count);
        Assert.Equal(2, records.Select(record => record.RequestId).Distinct().Count());
        Assert.Equal(new long?[] { 17, 31 }, records.Select(record => record.InputTokens));
        Assert.Equal(new long?[] { 4, 5 }, records.Select(record => record.OutputTokens));
        Assert.All(records, record =>
        {
            Assert.Equal("CTO", record.AgentName);
            Assert.Equal("synthetic-employee-cto", record.EmployeeIdentity);
            Assert.Equal(OllamaPolicy.Provider, record.Provider);
            Assert.Equal(OllamaPolicy.Model, record.RequestedModel);
            Assert.Equal("synthetic-organization", record.OrganizationIdentity);
            Assert.Equal(executionId, record.ExecutionId);
            Assert.Null(record.AssignmentId);
            Assert.Equal(UsageExecutionStatus.Completed, record.Status);
        });

        using var first = JsonDocument.Parse(terminal.Requests[0].Body);
        using var second = JsonDocument.Parse(terminal.Requests[1].Body);
        Assert.Equal(OllamaPolicy.Model, first.RootElement.GetProperty("model").GetString());
        Assert.Equal(OllamaPolicy.Model, second.RootElement.GetProperty("model").GetString());
        Assert.True(first.RootElement.TryGetProperty("tools", out var tools));
        Assert.Contains(tools.EnumerateArray(), toolDefinition =>
            toolDefinition.GetProperty("type").GetString() == "function");
        Assert.Contains("Synthetic tool result", second.RootElement
            .GetProperty("messages").GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SuccessfulStreamingAggregatesProviderUsageOnce()
    {
        var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(StreamReply()));
        await using var services = CreateServices(terminal);
        var executionId = StartExecution(services,
            AdvisoryExecutionPurpose.Delegation);
        using var scope = BeginExecution(services, executionId,
            AdvisoryExecutionPurpose.Delegation);
        var client = services.GetRequiredKeyedService<IChatClient>("CTO");
        var updates = new List<ChatResponseUpdate>();

        await foreach (var update in client.GetStreamingResponseAsync(
                           [new ChatMessage(ChatRole.User, "Stream synthetic evidence.")],
                           cancellationToken: TestContext.Current.CancellationToken))
        {
            updates.Add(update);
        }

        Assert.Contains("Synthetic streaming response",
            string.Concat(updates.Select(update => update.Text)),
            StringComparison.Ordinal);
        var record = Assert.Single(services.GetRequiredService<IUsageRecorder>()
            .GetRecords(executionId));
        Assert.True(record.IsStreaming);
        Assert.Equal(UsageExecutionStatus.Completed, record.Status);
        Assert.Equal(13, record.InputTokens);
        Assert.Equal(7, record.OutputTokens);
        Assert.Equal(20, record.TotalTokens);
        Assert.Equal(1, terminal.SendCount);
    }

    [Fact]
    public async Task CancellationDuringStreamingRecordsCancelledUsageAndLifecycle()
    {
        var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(StreamReply()));
        await using var services = CreateServices(terminal);
        var store = services.GetRequiredService<IExecutionLifecycleStore>();
        var runner = new ExecutionLifecycleRunner(
            store,
            NullLogger<ExecutionLifecycleRunner>.Instance);
        var executionId = Guid.NewGuid();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        var client = services.GetRequiredKeyedService<IChatClient>("CTO");

        var execution = runner.RunAsync(
            executionId,
            AdvisoryExecutionPurpose.IncidentInvestigation,
            new AdvisoryExecutionOrigin(
                Operator,
                AdvisoryExecutionPurpose.IncidentInvestigation),
            async () =>
            {
                using var scope = BeginExecution(
                    services,
                    executionId,
                    AdvisoryExecutionPurpose.IncidentInvestigation);
                await foreach (var update in client.GetStreamingResponseAsync(
                                   [new ChatMessage(ChatRole.User, "Cancel this stream.")],
                                   cancellationToken: source.Token))
                {
                    if (!string.IsNullOrEmpty(update.Text))
                    {
                        source.Cancel();
                    }
                }

                return true;
            },
            _ => ExecutionLifecycleStatus.Completed,
            source.Token,
            new WorkItemSeed("synthetic-organization", "Synthetic streaming cancellation"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => execution.WaitAsync(
            OllamaTestHost.WaitLimit, TestContext.Current.CancellationToken));

        var record = Assert.Single(services.GetRequiredService<IUsageRecorder>()
            .GetRecords(executionId));
        Assert.True(record.IsStreaming);
        Assert.Equal(UsageExecutionStatus.Cancelled, record.Status);
        Assert.NotNull(record.ErrorType);
        Assert.Equal(ExecutionLifecycleStatus.Cancelled,
            store.Get(executionId)!.State.Status);
        Assert.Equal(1, terminal.SendCount);
    }

    [Fact]
    public async Task CancellationDuringSyntheticRequestRecordsCancelledUsageAndLifecycle()
    {
        var started = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var terminal = new SyntheticOllamaTerminalHandler(
            async (_, cancellationToken) =>
            {
                started.TrySetResult();
                await Task.Delay(OllamaTestHost.WaitLimit, cancellationToken);
                throw new InvalidOperationException("Unreachable synthetic response.");
            });
        await using var services = CreateServices(terminal);
        var store = services.GetRequiredService<IExecutionLifecycleStore>();
        var runner = new ExecutionLifecycleRunner(
            store,
            NullLogger<ExecutionLifecycleRunner>.Instance);
        var executionId = Guid.NewGuid();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        var client = services.GetRequiredKeyedService<IChatClient>("CTO");

        var execution = runner.RunAsync(
            executionId,
            AdvisoryExecutionPurpose.IncidentInvestigation,
            new AdvisoryExecutionOrigin(
                Operator,
                AdvisoryExecutionPurpose.IncidentInvestigation),
            async () =>
            {
                using var scope = BeginExecution(
                    services,
                    executionId,
                    AdvisoryExecutionPurpose.IncidentInvestigation);
                await client.GetResponseAsync(
                    [new ChatMessage(ChatRole.User, "Cancel this request.")],
                    cancellationToken: source.Token);
                return true;
            },
            _ => ExecutionLifecycleStatus.Completed,
            source.Token,
            new WorkItemSeed("synthetic-organization", "Synthetic request cancellation"));

        try
        {
            await OllamaTestHost.UntilDispatchedAsync(started.Task, execution);
            source.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => execution.WaitAsync(
                OllamaTestHost.WaitLimit, TestContext.Current.CancellationToken));
        }
        finally
        {
            source.Cancel();
        }

        var record = Assert.Single(services.GetRequiredService<IUsageRecorder>()
            .GetRecords(executionId));
        Assert.Equal(UsageExecutionStatus.Cancelled, record.Status);
        Assert.NotNull(record.ErrorType);
        Assert.Equal(ExecutionLifecycleStatus.Cancelled,
            store.Get(executionId)!.State.Status);
        Assert.Equal(1, terminal.SendCount);
    }

    [Fact]
    public async Task ProviderFailureRecordsFailedUsageWithoutRetryOrFinancialValue()
    {
        var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(
                SyntheticOllamaResponses.Completion(
                    statusCode: HttpStatusCode.ServiceUnavailable)));
        await using var services = CreateServices(terminal);
        var store = services.GetRequiredService<IExecutionLifecycleStore>();
        var runner = new ExecutionLifecycleRunner(
            store,
            NullLogger<ExecutionLifecycleRunner>.Instance);
        var executionId = Guid.NewGuid();
        var client = services.GetRequiredKeyedService<IChatClient>("CTO");

        var failure = await Assert.ThrowsAsync<ClientResultException>(() => runner.RunAsync(
            executionId,
            AdvisoryExecutionPurpose.IncidentInvestigation,
            new AdvisoryExecutionOrigin(
                Operator,
                AdvisoryExecutionPurpose.IncidentInvestigation),
            async () =>
            {
                using var scope = BeginExecution(
                    services,
                    executionId,
                    AdvisoryExecutionPurpose.IncidentInvestigation);
                await client.GetResponseAsync(
                    [new ChatMessage(ChatRole.User, "Synthetic failure.")],
                    cancellationToken: TestContext.Current.CancellationToken);
                return true;
            },
            _ => ExecutionLifecycleStatus.Completed,
            TestContext.Current.CancellationToken,
            new WorkItemSeed("synthetic-organization", "Synthetic provider failure")));

        Assert.Equal((int)HttpStatusCode.ServiceUnavailable, failure.Status);
        var record = Assert.Single(services.GetRequiredService<IUsageRecorder>()
            .GetRecords(executionId));
        Assert.Equal(UsageExecutionStatus.Failed, record.Status);
        Assert.NotNull(record.ErrorType);
        Assert.Null(record.InputTokens);
        Assert.Null(record.OutputTokens);
        Assert.Equal(ExecutionLifecycleStatus.Failed,
            store.Get(executionId)!.State.Status);
        Assert.Equal(1, terminal.SendCount);
    }

    [Fact]
    public void RequestDeadlineIsConfiguredWithoutWallClockWaiting()
    {
        Assert.Equal(TimeSpan.FromSeconds(120), OllamaPolicy.RequestTimeout);
    }

    [Fact]
    public async Task UsageIncludesRegisteredEmployeeAndAssignmentCorrelation()
    {
        var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(Reply("Synthetic assigned response", 23, 9)));
        await using var services = CreateServices(terminal);
        var executionId = StartExecution(services,
            AdvisoryExecutionPurpose.Delegation);
        var sre = new SyntheticEmployeeDirectoryStore().Load()
            .RequireActive("SRE");
        var assignmentId = Guid.NewGuid();
        var assignment = new WorkAssignment(
            assignmentId,
            1,
            "synthetic-employee-cto",
            sre.Id,
            sre.AgentKey,
            "Investigate synthetic issue",
            "Collect synthetic evidence",
            System.Collections.Immutable.ImmutableArray.Create("Record a finding"),
            System.Collections.Immutable.ImmutableArray<string>.Empty,
            WorkAssignmentStatus.Planned);
        var store = services.GetRequiredService<IExecutionLifecycleStore>();
        store.RecordPlan(executionId, [assignment]);
        store.StartAssignment(executionId, assignmentId);
        using var advisoryScope = BeginExecution(
            services,
            executionId,
            AdvisoryExecutionPurpose.Delegation);
        using var assignmentScope = services.GetRequiredService<UsageExecutionContext>()
            .BeginScope(executionId, assignmentId);
        var client = services.GetRequiredKeyedService<IChatClient>("SRE");

        await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Use only the authorized assignment.")],
            cancellationToken: TestContext.Current.CancellationToken);

        var record = Assert.Single(services.GetRequiredService<IUsageRecorder>()
            .GetRecords(executionId));
        Assert.Equal("SRE", record.AgentName);
        Assert.Equal(sre.Id, record.EmployeeIdentity);
        Assert.Equal(OllamaPolicy.Provider, record.Provider);
        Assert.Equal(OllamaPolicy.Model, record.RequestedModel);
        Assert.Equal(OllamaPolicy.Model, record.ActualModel);
        Assert.Equal("synthetic-organization", record.OrganizationIdentity);
        Assert.Equal(executionId, record.ExecutionId);
        Assert.Equal(assignmentId, record.AssignmentId);
        Assert.Equal(23, record.InputTokens);
        Assert.Equal(9, record.OutputTokens);
        Assert.Equal(32, record.TotalTokens);
        Assert.Equal(1, terminal.SendCount);
    }

    [Fact]
    public async Task MissingTokenUsageRemainsUnknownWithoutFinancialRecords()
    {
        var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(ReplyWithoutUsage("No measured usage")));
        await using var services = CreateServices(terminal);
        var executionId = StartExecution(services,
            AdvisoryExecutionPurpose.Delegation);
        using var scope = BeginExecution(services, executionId,
            AdvisoryExecutionPurpose.Delegation);
        var client = services.GetRequiredKeyedService<IChatClient>("CTO");

        var response = await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Do not infer usage.")],
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("No measured usage", response.Text);
        var record = Assert.Single(services.GetRequiredService<IUsageRecorder>()
            .GetRecords(executionId));
        Assert.Null(record.InputTokens);
        Assert.Null(record.OutputTokens);
        Assert.Null(record.TotalTokens);
        Assert.Equal(OllamaPolicy.Model, record.ActualModel);
        Assert.Equal(OllamaPolicy.Model, record.RequestedModel);
        Assert.Equal(UsageExecutionStatus.Completed, record.Status);
        Assert.Empty(services.GetServices<IFinancialUsageRecorder>());
        Assert.Equal(1, terminal.SendCount);
    }

    private static ServiceProvider CreateServices(
        SyntheticOllamaTerminalHandler terminal)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<EmployeeDirectory>(
            new SyntheticEmployeeDirectoryStore().Load());
        services.AddSingleton<TimeProvider>(TimeProvider.System);
        services.AddSingleton<UsageExecutionContext>();
        services.AddSingleton<IUsageExecutionContext>(sp =>
            sp.GetRequiredService<UsageExecutionContext>());
        services.AddSingleton<InMemoryUsageRecorder>();
        services.AddSingleton<IUsageRecorder>(sp =>
            sp.GetRequiredService<InMemoryUsageRecorder>());
        services.AddSingleton<InMemoryExecutionLifecycleStore>();
        services.AddSingleton<IExecutionLifecycleStore>(sp =>
            sp.GetRequiredService<InMemoryExecutionLifecycleStore>());
        services.AddOllamaProvider(
            ["CTO", "SRE", "SoftwareEngineer", "QAEngineer"]);
        OllamaTestHost.AddSyntheticConstructionOverride(services, terminal);
        foreach (var key in new[] { "CTO", "SRE", "SoftwareEngineer", "QAEngineer" })
        {
            services.AddKeyedSingleton<AIAgent>(key, (sp, serviceKey) =>
                new ChatClientAgent(
                    sp.GetRequiredKeyedService<IChatClient>(serviceKey),
                    name: (string)serviceKey!));
        }

        var provider = services.BuildServiceProvider(
            new ServiceProviderOptions
            {
                ValidateScopes = true,
                ValidateOnBuild = true
            });
        OllamaTestHost.RequireSyntheticClients(provider, terminal);
        return provider;
    }

    private static Guid StartExecution(
        IServiceProvider services,
        AdvisoryExecutionPurpose purpose,
        string? organizationId = null)
    {
        var executionId = Guid.NewGuid();
        var origin = new AdvisoryExecutionOrigin(Operator, purpose);
        services.GetRequiredService<IExecutionLifecycleStore>().Start(
            executionId,
            purpose,
            new WorkItemSeed(
                organizationId ?? "synthetic-organization",
                "Synthetic local inference work."),
            origin);
        return executionId;
    }

    private static IDisposable BeginExecution(
        IServiceProvider services,
        Guid executionId,
        AdvisoryExecutionPurpose purpose) =>
        services.GetRequiredService<UsageExecutionContext>()
            .BeginAdvisoryScope(
                executionId,
                new AdvisoryExecutionOrigin(Operator, purpose));

    private static HttpResponseMessage Reply(
        string text,
        int inputTokens,
        int outputTokens)
    {
        var json = JsonSerializer.Serialize(new
        {
            id = $"chatcmpl-{Guid.NewGuid():N}",
            @object = "chat.completion",
            created = 1767225600,
            model = OllamaPolicy.Model,
            choices = new[]
            {
                new
                {
                    index = 0,
                    message = new { role = "assistant", content = text },
                    finish_reason = "stop"
                }
            },
            usage = new
            {
                prompt_tokens = inputTokens,
                completion_tokens = outputTokens,
                total_tokens = inputTokens + outputTokens
            }
        });
        return SyntheticOllamaResponses.JsonResponse(json);
    }

    private static HttpResponseMessage StreamReply()
    {
        var events = new object[]
        {
            new
            {
                id = "chatcmpl-ollama-stream",
                @object = "chat.completion.chunk",
                created = 1767225600,
                model = OllamaPolicy.Model,
                choices = new[]
                {
                    new
                    {
                        index = 0,
                        delta = new { role = "assistant", content = "Synthetic streaming " },
                        finish_reason = (string?)null
                    }
                }
            },
            new
            {
                id = "chatcmpl-ollama-stream",
                @object = "chat.completion.chunk",
                created = 1767225600,
                model = OllamaPolicy.Model,
                choices = new[]
                {
                    new
                    {
                        index = 0,
                        delta = new { content = "response" },
                        finish_reason = (string?)null
                    }
                }
            },
            new
            {
                id = "chatcmpl-ollama-stream",
                @object = "chat.completion.chunk",
                created = 1767225600,
                model = OllamaPolicy.Model,
                choices = Array.Empty<object>(),
                usage = new
                {
                    prompt_tokens = 13,
                    completion_tokens = 7,
                    total_tokens = 20
                }
            }
        };
        var body = string.Join(
            "\n\n",
            events.Select(value => $"data: {JsonSerializer.Serialize(value)}")) +
            "\n\ndata: [DONE]\n\n";
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                body,
                Encoding.UTF8,
                "text/event-stream")
        };
    }

    private static HttpResponseMessage ReplyWithoutUsage(string text)
    {
        var json = JsonSerializer.Serialize(new
        {
            id = "chatcmpl-ollama-no-usage",
            @object = "chat.completion",
            created = 1767225600,
            model = OllamaPolicy.Model,
            choices = new[]
            {
                new
                {
                    index = 0,
                    message = new { role = "assistant", content = text },
                    finish_reason = "stop"
                }
            }
        });
        return SyntheticOllamaResponses.JsonResponse(json);
    }

    public sealed record StructuredFinding(string Finding, bool Approved);
}
