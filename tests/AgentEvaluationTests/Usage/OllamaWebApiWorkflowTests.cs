using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Middleware;
using Agents.WebAPI.Security;
using AI.Ollama;
using AI.Ollama.Transport;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Organization.Application.Interfaces.Employees;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Models.Delegation;
using Organization.Contracts.Runtime;
using Organization.Contracts.Usage;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.WorkItems;
using Xunit;

namespace AgentEvaluationTests.Usage;

public sealed class OllamaWebApiWorkflowTests
{
    private static readonly string[] EmployeeKeys =
        ["CTO", "SRE", "SoftwareEngineer", "QAEngineer"];

    [Fact]
    public async Task ActualSequentialIncidentWorkflowPreservesEmployeesLifecycleAndAudit()
    {
        var terminal = RespondWith(
            Enumerable.Range(0, 4)
                .Select(index => Completion($"Synthetic employee response {index + 1}")));
        await using var factory = CreateFactory(terminal);
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);

        using var response = await client.PostAsJsonAsync(
            "/test/workflows/incident",
            new { IncidentDetails = "Synthetic local-provider incident" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken));
        var executionId = result.RootElement.GetProperty("executionId").GetGuid();
        Assert.Equal(4, terminal.SendCount);
        var employees = factory.Services.GetRequiredService<EmployeeDirectory>().Employees;
        Assert.Equal(4, employees.Count);
        Assert.Equal(EmployeeKeys.OrderBy(key => key, StringComparer.Ordinal),
            employees.Select(employee => employee.AgentKey)
                .OrderBy(key => key, StringComparer.Ordinal));

        var records = factory.Services.GetRequiredService<IUsageRecorder>()
            .GetRecords(executionId);
        Assert.Equal(new[] { "SRE", "SoftwareEngineer", "QAEngineer", "CTO" },
            records.Select(record => record.AgentName));
        Assert.All(records, record =>
        {
            Assert.Equal(OllamaPolicy.Provider, record.Provider);
            Assert.Equal(OllamaPolicy.Model, record.RequestedModel);
            Assert.Equal(executionId, record.ExecutionId);
            Assert.Equal(UsageExecutionStatus.Completed, record.Status);
        });

        var store = factory.Services.GetRequiredService<IExecutionLifecycleStore>();
        Assert.Equal(ExecutionLifecycleStatus.Completed,
            store.Get(executionId)!.State.Status);
        var work = store.GetWorkItem(executionId);
        Assert.NotNull(work);
        Assert.Equal("synthetic-organization", work.Work.OrganizationId);
        Assert.False(work.Work.IsAccepted);
        Assert.Empty(work.Work.Assignments);
        Assert.NotEmpty(store.GetAuditTrail(executionId));
    }

    [Fact]
    public async Task AuthenticatedCtoDelegationPreservesAssignmentIdentityAndAudit()
    {
        var plan = new DelegationPlan(
            "Investigate a synthetic local incident",
            "Use each organizational employee for a bounded investigation step.",
            true,
            [
                Assignment(1, "SRE"),
                Assignment(2, "SoftwareEngineer"),
                Assignment(3, "QAEngineer")
            ]);
        var replies = new List<string>
        {
            JsonSerializer.Serialize(plan),
            "Synthetic SRE findings",
            "Synthetic engineering assessment",
            "Synthetic QA assessment",
            "Synthetic CTO assessment"
        };
        var terminal = RespondWith(replies.Select((text, index) =>
            Completion(text, 20 + index, 5 + index)));
        await using var factory = CreateFactory(terminal);
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);

        using var response = await client.PostAsJsonAsync(
            "/test/cto/delegate",
            new { Objective = "Investigate the synthetic local incident" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(5, terminal.SendCount);
        var executions = factory.Services
            .GetRequiredService<IExecutionLifecycleStore>()
            .GetAll();
        var lifecycle = Assert.Single(executions);
        Assert.Equal(AdvisoryExecutionPurpose.Delegation, lifecycle.Purpose);
        Assert.Equal("local-human-operator", lifecycle.InitiatingPrincipal);
        Assert.Equal(ExecutionLifecycleStatus.Completed, lifecycle.State.Status);

        var store = factory.Services.GetRequiredService<IExecutionLifecycleStore>();
        var work = store.GetWorkItem(lifecycle.State.ExecutionId);
        Assert.NotNull(work);
        Assert.True(work.Work.PlanRecorded);
        var assignments = work.Work.Assignments;
        Assert.Equal(new[] { "SRE", "SoftwareEngineer", "QAEngineer" },
            assignments.Select(assignment => assignment.AgentKey));
        Assert.Equal(3, assignments.Select(assignment => assignment.AssignmentId)
            .Distinct().Count());
        Assert.All(assignments, assignment =>
            Assert.Equal(WorkAssignmentStatus.Completed, assignment.Status));
        Assert.NotEmpty(store.GetAuditTrail(lifecycle.State.ExecutionId));

        var records = factory.Services.GetRequiredService<IUsageRecorder>()
            .GetRecords(lifecycle.State.ExecutionId);
        Assert.Equal(5, records.Count);
        Assert.Equal(new[] { "CTO", "SRE", "SoftwareEngineer", "QAEngineer", "CTO" },
            records.Select(record => record.AgentName));
        var assignedRecords = records.Where(record => record.AssignmentId is not null).ToArray();
        Assert.Equal(3, assignedRecords.Length);
        foreach (var record in assignedRecords)
        {
            var assignment = Assert.Single(assignments,
                item => item.AssignmentId == record.AssignmentId);
            Assert.Equal(assignment.EmployeeId, record.EmployeeIdentity);
            Assert.Equal("synthetic-organization", record.OrganizationIdentity);
            Assert.Equal(OllamaPolicy.Provider, record.Provider);
            Assert.Equal(OllamaPolicy.Model, record.RequestedModel);
            Assert.Equal(UsageExecutionStatus.Completed, record.Status);
        }
        Assert.All(records.Where(record => record.AssignmentId is null), record =>
        {
            Assert.Equal("synthetic-employee-cto", record.EmployeeIdentity);
            Assert.Equal(lifecycle.State.ExecutionId, record.ExecutionId);
        });
    }

    private static WebApplicationFactory<Program> CreateFactory(
        SyntheticOllamaTerminalHandler terminal)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Inference:Provider"] = "Ollama",
            ["Inference:EnableLocalInference"] = "true",
            [LocalOperatorAuthenticationHandler.CredentialDigestConfigurationKey] =
                SyntheticIntegrationTestHost.OperatorCredentialDigest
        };

        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureAppConfiguration((_, configuration) =>
                {
                    configuration.Sources.Clear();
                    configuration.AddInMemoryCollection(settings);
                });
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<IEmployeeDirectoryStore>();
                    services.AddSingleton<IEmployeeDirectoryStore,
                        SyntheticEmployeeDirectoryStore>();
                    services.RemoveAll<OllamaTerminalFactory>();
                    services.AddSingleton<OllamaTerminalFactory>(
                        new SyntheticOllamaTerminalFactory(terminal));
                });
            });
    }

    private static SyntheticOllamaTerminalHandler RespondWith(
        IEnumerable<HttpResponseMessage> responses)
    {
        var queue = new Queue<HttpResponseMessage>(responses);
        return new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(queue.Dequeue()));
    }

    private static HttpResponseMessage Completion(
        string text,
        int inputTokens = 13,
        int outputTokens = 7)
    {
        var payload = JsonSerializer.Serialize(new
        {
            id = $"chatcmpl-webapi-{Guid.NewGuid():N}",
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
        return SyntheticOllamaResponses.JsonResponse(payload);
    }

    private static EmployeeAssignment Assignment(
        int sequence,
        string employeeRole) =>
        new(
            sequence,
            employeeRole,
            $"Synthetic {employeeRole} task",
            $"Perform the bounded {employeeRole} investigation.",
            ["Record deterministic findings"],
            ["Do not modify production or release code"]);
}
