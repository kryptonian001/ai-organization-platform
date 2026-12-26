using System.Runtime.CompilerServices;
using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Agents.Runtime.Middleware;
using Agents.WebAPI.Agents;
using Agents.WebAPI.Security;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Interfaces.Usage;
using Organization.Application.Security;
using Organization.Domain.Employees;
using Organization.Infrastructure.Security;
using Organization.Infrastructure.Runtime;
using Organization.Infrastructure.Usage;
using Xunit;

namespace AgentEvaluationTests.Usage;

public sealed class WorkflowUsageTests
{
    private static WebApplicationBuilder CreateBuilder()
    {
        var builder = WebApplication.CreateBuilder(
            new WebApplicationOptions
            {
                Args = []
            });

        builder.Services.AddSingleton<
            IUsageRecorder,
            InMemoryUsageRecorder>();

        builder.Services.AddSingleton<
            UsageExecutionContext>();

        builder.Services.AddSingleton<
            IUsageExecutionContext>(
                sp => sp.GetRequiredService<
                    UsageExecutionContext>());

        var directory =
            new SyntheticEmployeeDirectoryStore().Load();

        builder.Services.AddSingleton(directory);
        builder.Services.AddSingleton<
            IExecutionLifecycleStore,
            InMemoryExecutionLifecycleStore>();
        builder.Services.AddSingleton<ApprovedPilotResources>(
            new ApprovedPilotResources(Scope: null));
        builder.Services.AddSingleton(
            sp => new CtoToolAuthorization(
                sp.GetRequiredService<EmployeeDirectory>(),
                sp.GetRequiredService<IExecutionLifecycleStore>()));
        builder.Services.AddSingleton<
            IToolAuditJournal,
            InMemoryToolAuditJournal>();
        builder.Services.AddSingleton(TimeProvider.System);

        string[] agentNames =
        [
            "CTO",
            "SRE",
            "SoftwareEngineer",
            "QAEngineer"
        ];

        foreach (var agentName in agentNames)
        {
            builder.Services.AddKeyedSingleton<IChatClient>(
                agentName,
                (sp, key) =>
                {
                    var mock = new Mock<IChatClient>();
                    mock.Setup(x => x.GetResponseAsync(
                            It.IsAny<IEnumerable<ChatMessage>>(),
                            It.IsAny<ChatOptions?>(),
                            It.IsAny<CancellationToken>()))
                        .ReturnsAsync(
                            new ChatResponse(
                                new ChatMessage(
                                    ChatRole.Assistant,
                                    $"{key} completed."))
                            {
                                Usage = new UsageDetails
                                {
                                    InputTokenCount = 100,
                                    OutputTokenCount = 50,
                                    TotalTokenCount = 150
                                }
                            });
                    mock.Setup(x => x.GetStreamingResponseAsync(
                            It.IsAny<IEnumerable<ChatMessage>>(),
                            It.IsAny<ChatOptions?>(),
                            It.IsAny<CancellationToken>()))
                        .Returns((IEnumerable<ChatMessage> _, ChatOptions? _, CancellationToken cancellationToken) =>
                            CreateStream((string)key!, cancellationToken));

                    return new UsageTrackingChatClient(
                        mock.Object,
                        sp.GetRequiredService<IUsageRecorder>(),
                        sp.GetRequiredService<UsageExecutionContext>(),
                        (string)key!,
                        "Mock",
                        "test-model",
                        sp.GetRequiredService<ILogger<UsageTrackingChatClient>>());
                });

            builder.Services.AddKeyedSingleton<
                IEmployeeExecutionContext>(
                    agentName,
                    (sp, key) => new DirectoryEmployeeExecutionContext(
                        sp.GetRequiredService<EmployeeDirectory>(),
                        sp.GetRequiredService<IUsageExecutionContext>(),
                        (string)key!));
        }

        builder.AddExecutiveAgents();
        builder.AddIncidentWorkflowAgents();
        builder.AddIncidentInvestigationWorkflow();

        return builder;
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> CreateStream(
        string role,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        yield return new ChatResponseUpdate
        {
            Role = ChatRole.Assistant,
            Contents = [new TextContent($"{role} completed.")]
        };

        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        yield return new ChatResponseUpdate
        {
            Contents =
            [
                new UsageContent(new UsageDetails
                {
                    InputTokenCount = 100,
                    OutputTokenCount = 50,
                    TotalTokenCount = 150
                })
            ]
        };
    }

    [Theory]
    [InlineData(nameof(AgentRoles.CTO))]
    [InlineData(nameof(AgentRoles.SRE))]
    [InlineData(nameof(AgentRoles.SoftwareEngineer))]
    [InlineData(nameof(AgentRoles.QAEngineer))]
    public async Task USGH_006_ActualAgentRecordsUsage(
        string role)
    {
        var builder = CreateBuilder();

        await using var app = builder.Build();

        var agent =
            app.Services.GetRequiredKeyedService<AIAgent>(
                role);

        await agent.RunAsync(
            "Synthetic evaluation request.",
            cancellationToken:
                TestContext.Current.CancellationToken);

        var recorder =
            app.Services.GetRequiredService<IUsageRecorder>();

        var record = Assert.Single(recorder.GetRecords());

        Assert.Equal(role, record.AgentName);
        Assert.Equal(150L, record.TotalTokens);
    }

    [Fact]
    public async Task USGH_007_WorkflowUsageIsCorrelated()
    {
        var builder = CreateBuilder();

        await using var app = builder.Build();

        var workflow =
            app.Services.GetRequiredKeyedService<AIAgent>(
                "incident-investigation-agent");

        var context =
            app.Services.GetRequiredService<
                IUsageExecutionContext>();

        var recorder =
            app.Services.GetRequiredService<IUsageRecorder>();

        var executionId = Guid.NewGuid();

        using (context.BeginScope(executionId))
        {
            await workflow.RunAsync(
                "Investigate a synthetic website failure.",
                cancellationToken:
                    TestContext.Current.CancellationToken);
        }

        var records = recorder.GetRecords(executionId);

        Assert.Equal(4, records.Count);

        Assert.Equal(
            new[]
            {
                "SRE",
                "SoftwareEngineer",
                "QAEngineer",
                "CTO"
            },
            records.Select(x => x.AgentName).ToArray());

        Assert.All(records, record =>
        {
            Assert.Equal(
                executionId,
                record.ExecutionId);

            Assert.Null(record.AssignmentId);
            Assert.Equal(100L, record.InputTokens);
            Assert.Equal(50L, record.OutputTokens);
            Assert.Equal(150L, record.TotalTokens);
        });

        Assert.Equal(
            600L,
            records.Sum(x => x.TotalTokens!.Value));
    }
}