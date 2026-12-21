using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using AgentEvaluationTests.Infrastructure;
using System.Runtime.CompilerServices;
using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Moq;
using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Models;
using Xunit;
using Organization.Contracts.Runtime;
using Organization.Application.Interfaces.Runtime;
using Organization.Domain.Executions;

namespace AgentEvaluationTests.Usage;

public sealed class WorkflowHttpIntegrationTests
{
    private static readonly string[] Roles =
        ["CTO", "SRE", "SoftwareEngineer", "QAEngineer"];

    private static WebApplicationFactory<Program> CreateFactory(bool fail = false)
    {
        var settings = SyntheticIntegrationTestHost.CreateSettings();

        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                SyntheticIntegrationTestHost.Configure(
                    builder,
                    "Development",
                    settings);

                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<IUsageExecutionContext>();
                    services.AddSingleton<ObservedExecutionContext>();
                    services.AddSingleton<IUsageExecutionContext>(
                        sp => sp.GetRequiredService<ObservedExecutionContext>());

                    foreach (var role in Roles)
                    {
                        services.RemoveAllKeyed<IChatClient>(role);
                        services.AddKeyedSingleton<IChatClient>(role, (sp, key) =>
                        {
                            var name = (string)key!;
                            var mock = new Mock<IChatClient>();
                            mock.Setup(x => x.GetStreamingResponseAsync(
                                    It.IsAny<IEnumerable<ChatMessage>>(),
                                    It.IsAny<ChatOptions?>(),
                                    It.IsAny<CancellationToken>()))
                                .Returns((IEnumerable<ChatMessage> _, ChatOptions? _, CancellationToken token) =>
                                    CreateStream(name, fail && name == "SRE", token));
                            mock.Setup(x => x.GetResponseAsync(
                                    It.IsAny<IEnumerable<ChatMessage>>(),
                                    It.IsAny<ChatOptions?>(),
                                    It.IsAny<CancellationToken>()))
                                .Returns((IEnumerable<ChatMessage> _, ChatOptions? _, CancellationToken token) =>
                                    CreateResponse(name, fail && name == "SRE", token));

                            return new UsageTrackingChatClient(
                                mock.Object,
                                sp.GetRequiredService<IUsageRecorder>(),
                                sp.GetRequiredService<UsageExecutionContext>(),
                                name, "Mock", "test-model",
                                sp.GetRequiredService<ILogger<UsageTrackingChatClient>>());
                        });
                    }

                    if (fail)
                    {
                        services.RemoveAllKeyed<AIAgent>("incident-investigation-agent");
                        services.AddKeyedSingleton<AIAgent>("incident-investigation-agent", (sp, _) =>
                            new ChatClientAgent(sp.GetRequiredKeyedService<IChatClient>("SRE"), name: "SRE"));
                    }
                });
            });
    }

    private static Task<ChatResponse> CreateResponse(string role, bool fail, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (fail)
        {
            throw new InvalidOperationException("Synthetic workflow failure");
        }

        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, $"{role} completed."))
        {
            Usage = new UsageDetails { InputTokenCount = 100, OutputTokenCount = 50, TotalTokenCount = 150 }
        });
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> CreateStream(
        string role, bool fail, [EnumeratorCancellation] CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (fail)
        {
            throw new InvalidOperationException("Synthetic workflow failure");
        }

        yield return new ChatResponseUpdate
        {
            Role = ChatRole.Assistant,
            Contents = [new TextContent($"{role} completed.")]
        };
        await Task.Yield();
        token.ThrowIfCancellationRequested();
        yield return new ChatResponseUpdate
        {
            Contents = [new UsageContent(new UsageDetails
            {
                InputTokenCount = 100, OutputTokenCount = 50, TotalTokenCount = 150
            })]
        };
    }

    [Fact]
    public async Task IncidentEndpointCreatesAndReturnsCorrelatedExecution()
    {
        await using var factory = CreateFactory();
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);

        var executionIds = new List<Guid>();
        for (var i = 0; i < 2; i++)
        {
            using var response = await client.PostAsJsonAsync(
                "/test/workflows/incident",
                new IncidentTestRequest("Synthetic incident"),
                TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<WorkflowResponse>(
                cancellationToken: TestContext.Current.CancellationToken);
            Assert.NotNull(body);
            Assert.NotEqual(Guid.Empty, body.ExecutionId);
            Assert.Equal("incident-investigation", body.Workflow);
            Assert.False(string.IsNullOrWhiteSpace(body.Response));
            executionIds.Add(body.ExecutionId);
        }

        Assert.NotEqual(executionIds[0], executionIds[1]);
        var recorder = factory.Services.GetRequiredService<IUsageRecorder>();
        Assert.Equal(8, recorder.GetRecords().Count);
        foreach (var executionId in executionIds)
        {
            var records = recorder.GetRecords(executionId);
            Assert.Equal(new[] { "SRE", "SoftwareEngineer", "QAEngineer", "CTO" },
                records.Select(record => record.AgentName));
            Assert.All(records, record =>
            {
                Assert.Equal(executionId, record.ExecutionId);
                Assert.Null(record.AssignmentId);
                Assert.Equal(150L, record.TotalTokens);
            });
        }

        var observations = factory.Services.GetRequiredService<ObservedExecutionContext>().DisposedScopes.ToArray();
        Assert.Equal(2, observations.Length);
        Assert.Equal(executionIds, observations.Select(observation => observation.ExecutionId));
        Assert.All(observations, observation =>
        {
            Assert.Equal(observation.ExecutionId, observation.DuringDisposal?.ExecutionId);
            Assert.Null(observation.Before);
            Assert.Null(observation.After);
        });

        var lifecycles = factory.Services
            .GetRequiredService<IExecutionLifecycleStore>();

        Assert.Equal(2, lifecycles.GetAll().Count);

        foreach (var executionId in executionIds)
        {
            var lifecycle = lifecycles.Get(executionId);

            Assert.NotNull(lifecycle);

            Assert.Equal(
                ExecutionLifecycleStatus.Completed,
                lifecycle.State.Status);

            Assert.Equal(
                "local-human-operator",
                lifecycle.InitiatingPrincipal);

            Assert.Equal(
                AdvisoryExecutionPurpose.IncidentInvestigation,
                lifecycle.Purpose);

            var work = lifecycles.GetWorkItem(executionId);
            Assert.NotNull(work);
            Assert.Equal(executionId, work.Execution.State.ExecutionId);
            Assert.Equal(executionId, work.Work.Id);
            Assert.Equal(executionId, work.Work.ExecutionId);
            Assert.Equal("synthetic-organization", work.Work.OrganizationId);
            Assert.Equal("Synthetic incident", work.Work.Objective);
            Assert.False(work.Work.PlanRecorded);
            Assert.Empty(work.Work.Assignments);
            Assert.False(work.Work.IsAccepted);
        }
    }

    [Fact]
    public async Task IncidentEndpointRestoresContextWhenWorkflowFails()
    {
        await using var factory = CreateFactory(fail: true);
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);

        using var response = await client.PostAsJsonAsync(
            "/test/workflows/incident",
            new IncidentTestRequest("Synthetic incident"),
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);

        var observation = Assert.Single(
            factory.Services.GetRequiredService<ObservedExecutionContext>().DisposedScopes);
        Assert.NotEqual(Guid.Empty, observation.ExecutionId);
        Assert.Equal(observation.ExecutionId, observation.DuringDisposal?.ExecutionId);
        Assert.Null(observation.Before);
        Assert.Null(observation.After);
        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>()
            .GetRecords(observation.ExecutionId));
        Assert.Equal("SRE", record.AgentName);


        var lifecycle = factory.Services
            .GetRequiredService<IExecutionLifecycleStore>()
            .Get(observation.ExecutionId);

        Assert.NotNull(lifecycle);

        Assert.Equal(
            ExecutionLifecycleStatus.Failed,
            lifecycle.State.Status);
    }

    [Fact]
    public async Task DevUiIsNotMappedInDevelopment()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });
        using var response = await client.GetAsync("/devui/", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private sealed record WorkflowResponse(Guid ExecutionId, string Workflow, string Response);

    private sealed class ObservedExecutionContext(UsageExecutionContext inner) : IUsageExecutionContext
    {
        public ConcurrentQueue<ScopeObservation> DisposedScopes { get; } = new();

        public Organization.Contracts.Financial.UsageExecutionContextSnapshot GetCurrentSnapshot() =>
            inner.GetCurrentSnapshot();

        public IDisposable BeginScope(Guid executionId, Guid? assignmentId = null)
        {
            var before = inner.Current;
            var scope = inner.BeginScope(executionId, assignmentId);
            return new ObservedScope(() =>
            {
                var duringDisposal = inner.Current;
                scope.Dispose();
                DisposedScopes.Enqueue(new ScopeObservation(executionId, before, duringDisposal, inner.Current));
            });
        }

        public ExecutionScopeSnapshot GetExecutionScopeSnapshot()
        {
            return inner.GetExecutionScopeSnapshot();
        }

        public IDisposable BeginAdvisoryScope(
            Guid executionId,
            AdvisoryExecutionOrigin origin)
        {
            var before = inner.Current;

            var scope = inner.BeginAdvisoryScope(
                executionId,
                origin);

            return new ObservedScope(() =>
            {
                var duringDisposal = inner.Current;

                scope.Dispose();

                DisposedScopes.Enqueue(
                    new ScopeObservation(
                        executionId,
                        before,
                        duringDisposal,
                        inner.Current));
            });
        }
    }

    private sealed record ScopeObservation(
        Guid ExecutionId,
        UsageExecutionContext.ContextState? Before,
        UsageExecutionContext.ContextState? DuringDisposal,
        UsageExecutionContext.ContextState? After);

    private sealed class ObservedScope(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
}
