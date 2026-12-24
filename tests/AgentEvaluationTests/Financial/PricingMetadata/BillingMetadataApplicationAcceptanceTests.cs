using AgentEvaluationTests.Delegation;
using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Agents.WebAPI.Configuration;
using Agents.WebAPI.Security;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Usage;
using Organization.Application.Runtime;
using Organization.Application.Services.Runtime;
using Organization.Contracts.Financial;
using Organization.Contracts.Models;
using Organization.Contracts.Models.Delegation;
using Organization.Contracts.Runtime;
using Organization.Contracts.Usage;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.WorkItems;

namespace AgentEvaluationTests.Financial.PricingMetadata;

public sealed class BillingMetadataApplicationAcceptanceTests
{
    private sealed record RegisteredOrganizationToolResult(
        string Name,
        string OrganizationId,
        int EmployeeCount,
        string[] ActiveEmployees,
        bool ProductionDeploymentRequiresApproval);

    private static WebApplicationFactory<Program> CreateFactory(
        SyntheticOpenAIBillingTransport transport,
        string environment = "Production")
    {
        var settings = SyntheticIntegrationTestHost.CreateSettings();
        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment(environment);
                builder.ConfigureAppConfiguration((_, configuration) =>
                {
                    configuration.Sources.Clear();
                    configuration.AddInMemoryCollection(settings);
                });
                builder.ConfigureTestServices(services =>
                {
                    SyntheticIntegrationTestHost.RegisterSyntheticPricingScheduleValidator(services);
                    SyntheticIntegrationTestHost.RegisterSyntheticFinancialAuthority(services, settings);
                    SyntheticIntegrationTestHost.RegisterSyntheticExecutionContext(services);
                    services.RemoveAll<HttpMessageHandler>();
                    services.AddSingleton<HttpMessageHandler>(transport);
                    SyntheticIntegrationTestHost.RegisterTerminalHandler(services, transport);
                    SyntheticIntegrationTestHost.RegisterSyntheticInputTokenBoundCalculator(services);
                });
            });
    }

    private static ExecutionAuditReport AssertUsageAuditReferences(
        ExecutionAuditReader reader,
        Guid executionId,
        IReadOnlyList<TokenUsageRecord> usage)
    {
        var report = Assert.IsType<ExecutionAuditReport>(reader.Get(executionId));
        Assert.Equal(executionId, report.ExecutionId);
        Assert.Equal(usage.Count, report.UsageReferences.Length);
        Assert.Equal(
            usage.Select(record => record.RequestId).OrderBy(id => id),
            report.UsageReferences.Select(reference => reference.RequestId).OrderBy(id => id));

        foreach (var record in usage)
        {
            var reference = Assert.Single(report.UsageReferences,
                candidate => candidate.RequestId == record.RequestId);
            Assert.Equal(record.ExecutionId, reference.ExecutionId);
            Assert.Equal(record.AssignmentId, reference.AssignmentId);
            Assert.Equal(record.EmployeeIdentity, reference.EmployeeIdentity);
            Assert.Equal(record.StartedAt, reference.StartedAt);
            Assert.Equal(record.CompletedAt, reference.CompletedAt);
            Assert.Equal(record.Status, reference.Status);
        }

        return report;
    }

    [Fact]
    public async Task R1_RegisteredWorkflowEndpointCorrelatesUsageAndFinancialResults()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        foreach (var role in new[] { "SRE", "SoftwareEngineer", "QAEngineer", "CTO" })
        {
            transport.EnqueueJson(OpenAIBillingResponseFixtures.CompleteUsageFixture(),
                requestId: $"req_workflow_{role}");
        }

        await using var factory = CreateFactory(transport, "Development");

        var roles = new[]
        {
            "SRE",
            "SoftwareEngineer",
            "QAEngineer",
            "CTO"
        };

        var capturedContexts =
            new List<EmployeeExecutionSnapshot>();

        transport.SetBeforeSend((_, _) =>
        {
            var role = roles[capturedContexts.Count];

            var context = factory.Services
                .GetRequiredKeyedService<
                    IEmployeeExecutionContext>(role);

            capturedContexts.Add(context.Capture());
        });

        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);
        using var response = await client.PostAsJsonAsync(
            "/test/workflows/incident",
            new IncidentTestRequest("Synthetic financial workflow"),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken));
        var executionId = payload.RootElement.GetProperty("executionId").GetGuid();
        var usage = factory.Services.GetRequiredService<IUsageRecorder>().GetRecords(executionId);
        var financial = factory.Services.GetRequiredService<IFinancialUsageRecorder>().GetFinancialRecords(executionId);
        var auditReader = factory.Services.GetRequiredService<ExecutionAuditReader>();

        Assert.Equal(4, transport.SendCount);
        Assert.Equal(4, usage.Count);
        Assert.Equal(4, financial.Count);
        Assert.All(usage, record => Assert.Null(record.AssignmentId));
        var auditReport = AssertUsageAuditReferences(auditReader, executionId, usage);
        Assert.All(auditReport.UsageReferences, reference =>
            Assert.Equal(UsageCorrelationStatus.Unassigned, reference.CorrelationStatus));
        Assert.Empty(auditReport.Events.SelectMany(entry => entry.Assignments));
        foreach (var record in usage)
        {
            var cost = Assert.Single(financial, item => item.RequestId == record.RequestId);
            Assert.Equal(record.ExecutionId, cost.ExecutionId);
            Assert.Equal(record.AssignmentId, cost.AssignmentId);
            Assert.Equal(record.EmployeeIdentity, cost.EmployeeIdentity);
            Assert.Equal(record.ProviderRequestId, cost.ProviderRequestId);
            Assert.Equal(record.ProviderCompletionId, cost.ProviderCompletionId);
            Assert.Equal(UsageCostStatus.UnsupportedBillingEvidence, cost.Status);
            Assert.Null(cost.TotalCost);
        }

        Assert.Equal(4, capturedContexts.Count);

        for (var i = 0; i < roles.Length; i++)
        {
            var captured = capturedContexts[i];

            Assert.Equal(
                roles[i],
                captured.RegisteredAgentKey);

            Assert.Equal(
                SyntheticIntegrationTestHost.ExpectedEmployee(roles[i]),
                captured.EmployeeId);

            Assert.Equal(executionId, captured.ExecutionId);

            Assert.Null(captured.AssignmentId);

            Assert.Equal(
                "local-human-operator",
                captured.InitiatingPrincipal);

            Assert.Equal(
                AdvisoryExecutionPurpose.IncidentInvestigation,
                captured.Purpose);

            Assert.False(captured.HasResourceAuthority);
        }
    }

    [Fact]
    public async Task R1_DelegationServiceBoundaryCorrelatesFinancialAssignmentAttribution()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        var plan = DelegationTestData.CreatePlan(DelegationTestData.CreateAssignment(1, "SRE"));
        transport.EnqueueJson(SyntheticOpenAIResponses.Completion(content: JsonSerializer.Serialize(plan)),
            requestId: "req_delegation_plan");
        transport.EnqueueJson(SyntheticOpenAIResponses.Completion(content: "Synthetic SRE result"),
            requestId: "req_delegation_sre");
        transport.EnqueueJson(SyntheticOpenAIResponses.Completion(content: "Synthetic executive assessment"),
            requestId: "req_delegation_assessment");

        await using var factory = CreateFactory(transport, "Development");

        var roles = new[]
        {
            "CTO",
            "SRE",
            "CTO"
        };

        var capturedContexts =
            new List<EmployeeExecutionSnapshot>();

        transport.SetBeforeSend((_, _) =>
        {
            var role = roles[capturedContexts.Count];

            var context = factory.Services
                .GetRequiredKeyedService<
                    IEmployeeExecutionContext>(role);

            capturedContexts.Add(context.Capture());
        });


        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);
        using var response = await client.PostAsJsonAsync(
            "/test/cto/delegate",
            new DelegationRequest("Investigate the synthetic website failure."),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<DelegationResult>(
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(result);
        var assignment = Assert.Single(result.Results);
        var usage = factory.Services.GetRequiredService<IUsageRecorder>().GetRecords(result.ExecutionId);
        var financial = factory.Services.GetRequiredService<IFinancialUsageRecorder>().GetFinancialRecords(result.ExecutionId);
        var auditReader = factory.Services.GetRequiredService<ExecutionAuditReader>();

        Assert.Equal(3, transport.SendCount);
        Assert.Equal(3, usage.Count);
        Assert.Equal(3, financial.Count);
        foreach (var record in usage)
        {
            var cost = Assert.Single(financial, item => item.RequestId == record.RequestId);
            Assert.Equal(record.EmployeeIdentity, cost.EmployeeIdentity);
            Assert.Equal(record.ExecutionId, cost.ExecutionId);
            Assert.Equal(record.AssignmentId, cost.AssignmentId);
            Assert.Equal(UsageCostStatus.UnsupportedBillingEvidence, cost.Status);
            Assert.Null(cost.TotalCost);
        }

        var sreUsage = Assert.Single(usage, record => record.AgentName == "SRE");
        Assert.Equal("synthetic-employee-sre", sreUsage.EmployeeIdentity);
        Assert.Equal(assignment.AssignmentId, sreUsage.AssignmentId);
        var work = factory.Services.GetRequiredService<IExecutionLifecycleStore>()
            .GetWorkItem(result.ExecutionId);
        Assert.NotNull(work);
        var storedAssignment = Assert.Single(work.Work.Assignments);
        Assert.Equal(sreUsage.ExecutionId, work.Work.ExecutionId);
        Assert.Equal(sreUsage.AssignmentId, storedAssignment.AssignmentId);
        Assert.Equal(sreUsage.EmployeeIdentity, storedAssignment.EmployeeId);
        Assert.Equal(sreUsage.AgentName, storedAssignment.AgentKey);
        Assert.All(usage.Where(record => record.AgentName == "CTO"), record =>
        {
            Assert.Equal("synthetic-employee-cto", record.EmployeeIdentity);
            Assert.Null(record.AssignmentId);
        });
        var auditReport = AssertUsageAuditReferences(auditReader, result.ExecutionId, usage);
        var matchedUsage = Assert.Single(auditReport.UsageReferences,
            reference => reference.AssignmentId == assignment.AssignmentId);
        Assert.Equal(UsageCorrelationStatus.MatchedAssignment, matchedUsage.CorrelationStatus);
        Assert.Equal(2, auditReport.UsageReferences.Count(reference =>
            reference.CorrelationStatus == UsageCorrelationStatus.Unassigned));
        Assert.Contains(auditReport.Events.SelectMany(entry => entry.Assignments),
            reference => reference.AssignmentId == assignment.AssignmentId &&
                         reference.EmployeeId == "synthetic-employee-sre");

        Assert.Equal(3, capturedContexts.Count);

        Assert.All(capturedContexts, captured =>
        {
            Assert.Equal(
                result.ExecutionId,
                captured.ExecutionId);

            Assert.Equal(
                "local-human-operator",
                captured.InitiatingPrincipal);

            Assert.Equal(
                AdvisoryExecutionPurpose.Delegation,
                captured.Purpose);

            Assert.False(captured.HasResourceAuthority);
        });

        Assert.Equal("CTO", capturedContexts[0].RegisteredAgentKey);

        Assert.Equal("SRE", capturedContexts[1].RegisteredAgentKey);

        Assert.Equal("CTO", capturedContexts[2].RegisteredAgentKey);

        Assert.Null(capturedContexts[0].AssignmentId);

        Assert.Equal(
            assignment.AssignmentId,
            capturedContexts[1].AssignmentId);

        Assert.Null(capturedContexts[2].AssignmentId);
    }

    [Fact]
    public async Task DelegationEscalationStopsLaterProviderSends()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        var plan = DelegationTestData.CreatePlan(
            DelegationTestData.CreateAssignment(1, "SRE"),
            DelegationTestData.CreateAssignment(2, "SoftwareEngineer"));
        transport.EnqueueJson(SyntheticOpenAIResponses.Completion(content: JsonSerializer.Serialize(plan)),
            requestId: "req_escalation_plan");
        transport.EnqueueJson(SyntheticOpenAIResponses.Completion(content: "REQUEST_ESCALATION"),
            requestId: "req_escalation_sre");
        transport.EnqueueJson(SyntheticOpenAIResponses.Completion(content: "Synthetic executive assessment"),
            requestId: "req_escalation_assessment");
        await using var factory = CreateFactory(transport, "Development");
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(factory);

        using var response = await client.PostAsJsonAsync("/test/cto/delegate",
            new DelegationRequest("Investigate the synthetic website failure."),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<DelegationResult>(
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(result);
        Assert.Equal("Failed", result.Status);
        Assert.Equal("Synthetic executive assessment", result.ExecutiveAssessment);
        Assert.Equal(2, result.Plan.Assignments.Length);
        var resultAssignment = Assert.Single(result.Results);
        Assert.Equal("SRE", resultAssignment.EmployeeRole);
        Assert.Equal("Failed", resultAssignment.Status);
        Assert.Equal(3, transport.SendCount);
        Assert.DoesNotContain(transport.Requests, request => request.Contains("You are a Senior Software Engineer.", StringComparison.Ordinal));

        var usage = factory.Services.GetRequiredService<IUsageRecorder>().GetRecords(result.ExecutionId);
        var financial = factory.Services.GetRequiredService<IFinancialUsageRecorder>().GetFinancialRecords(result.ExecutionId);
        var auditReader = factory.Services.GetRequiredService<ExecutionAuditReader>();
        Assert.Equal(3, usage.Count);
        Assert.Equal(3, financial.Count);
        Assert.Equal(2, usage.Count(record => record.AgentName == "CTO"));
        Assert.DoesNotContain(usage, record => record.AgentName == "SoftwareEngineer");
        foreach (var record in usage)
        {
            var cost = Assert.Single(financial, item => item.RequestId == record.RequestId);
            Assert.Equal(record.ExecutionId, cost.ExecutionId);
            Assert.Equal(record.AssignmentId, cost.AssignmentId);
            Assert.Equal(record.EmployeeIdentity, cost.EmployeeIdentity);
            Assert.Equal(record.ProviderRequestId, cost.ProviderRequestId);
            Assert.Equal(record.ProviderCompletionId, cost.ProviderCompletionId);
            Assert.Equal(UsageCostStatus.UnsupportedBillingEvidence, cost.Status);
            Assert.Null(cost.TotalCost);
        }
        var sreUsage = Assert.Single(usage, record => record.AgentName == "SRE");
        Assert.Equal("synthetic-employee-sre", sreUsage.EmployeeIdentity);
        Assert.Equal(resultAssignment.AssignmentId, sreUsage.AssignmentId);
        Assert.All(usage.Where(record => record.AgentName == "CTO"), record =>
        {
            Assert.Equal("synthetic-employee-cto", record.EmployeeIdentity);
            Assert.Null(record.AssignmentId);
        });
        var work = factory.Services.GetRequiredService<IExecutionLifecycleStore>().GetWorkItem(result.ExecutionId);
        Assert.NotNull(work);
        Assert.Equal(ExecutionLifecycleStatus.Failed, work.Execution.State.Status);
        Assert.True(work.Execution.State.IsTerminal);
        Assert.False(work.Work.IsAccepted);
        Assert.Equal(sreUsage.ExecutionId, work.Work.ExecutionId);
        Assert.Equal(new[] { WorkAssignmentStatus.Failed, WorkAssignmentStatus.NotExecuted },
            work.Work.Assignments.Select(assignment => assignment.Status));
        var storedAssignment = work.Work.Assignments[0];
        Assert.Equal(sreUsage.AssignmentId, storedAssignment.AssignmentId);
        Assert.Equal(sreUsage.EmployeeIdentity, storedAssignment.EmployeeId);
        Assert.Equal(sreUsage.AgentName, storedAssignment.AgentKey);
        Assert.Equal("SoftwareEngineer", work.Work.Assignments[1].AgentKey);
        var escalation = Assert.Single(work.Work.Escalations,
            record => record.TargetKind == ReportingAuthorityKind.Employee);
        Assert.Equal(EscalationReason.EmployeeRequested, escalation.Reason);
        Assert.Equal(sreUsage.AssignmentId, escalation.AssignmentId);
        Assert.Equal(sreUsage.EmployeeIdentity, escalation.RelatedEmployeeId);
        Assert.Equal("synthetic-employee-cto", escalation.TargetEmployeeId);
        var ownerReview = Assert.Single(work.Work.Escalations,
            record => record.TargetKind == ReportingAuthorityKind.HumanOwner);
        Assert.Equal(EscalationReason.HumanReviewRequired, ownerReview.Reason);
        Assert.Equal(2, work.Work.Escalations.Length);

        var auditReport = AssertUsageAuditReferences(auditReader, result.ExecutionId, usage);
        Assert.Equal(UsageCorrelationStatus.MatchedAssignment,
            Assert.Single(auditReport.UsageReferences,
                reference => reference.AssignmentId == storedAssignment.AssignmentId).CorrelationStatus);
        Assert.Equal(2, auditReport.UsageReferences.Count(reference =>
            reference.CorrelationStatus == UsageCorrelationStatus.Unassigned));
        var failureAudit = Assert.Single(auditReport.Events, entry =>
            entry.Kind == ExecutionAuditKind.AssignmentFinished);
        Assert.Equal(storedAssignment.AssignmentId, failureAudit.ChangedAssignmentId);
        var failureEscalation = Assert.Single(failureAudit.Escalations,
            record => record.TargetKind == ReportingAuthorityKind.Employee);
        Assert.Equal(escalation, failureEscalation);
        var terminalAudit = Assert.Single(auditReport.Events, entry =>
            entry.Kind == ExecutionAuditKind.LifecycleChanged &&
            entry.LifecycleStatus == ExecutionLifecycleStatus.Failed);
        Assert.Equal(work.Work.Assignments.Select(item => item.Status),
            terminalAudit.Assignments.Select(item => item.Status));
        Assert.Equal(work.Work.Escalations.ToArray(), terminalAudit.Escalations.ToArray());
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
        Assert.Equal(300, record.ReasoningTokens);
        Assert.Equal("req_application_role", record.ProviderRequestId);
        Assert.Equal("chatcmpl-billing-meta-001", record.ProviderCompletionId);
        Assert.Equal(Organization.Contracts.Financial.ProcessingTiers.Standard, record.ActualProcessingTier);
        Assert.Equal(BillingEvidenceStatus.Unsupported, record.MetadataEvidence?.CacheWrite?.Status);
        Assert.Null(record.CacheWriteTokens);
        Assert.Empty(record.CacheWriteRetentionTokens);
        Assert.True(record.HasUsageData);
    }

    [Theory]
    [InlineData("SRE")]
    [InlineData("SoftwareEngineer")]
    [InlineData("QAEngineer")]
    public async Task R1_RegisteredRoleAgentRecordsCorrelatedBillingMetadata(string role)
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueJson(OpenAIBillingResponseFixtures.CompleteUsageFixture(), requestId: "req_registered_role");
        await using var factory = CreateFactory(transport);
        var execution = Guid.NewGuid(); var assignment = Guid.NewGuid();
        using (factory.Services.GetRequiredService<UsageExecutionContext>().BeginScope(execution, assignment))
        {
            var agent = factory.Services.GetRequiredKeyedService<AIAgent>(role);
            var result = await agent.RunAsync("Synthetic role execution", cancellationToken: TestContext.Current.CancellationToken);
            Assert.Contains("Synthetic billing response", result.Text);
        }
        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Equal(1, transport.SendCount); Assert.Equal(role, record.AgentName);
        Assert.Equal(SyntheticIntegrationTestHost.ExpectedEmployee(role), record.EmployeeIdentity);
        Assert.Equal(execution, record.ExecutionId); Assert.Equal(assignment, record.AssignmentId);
        Assert.NotEqual(Guid.Empty, record.RequestId); Assert.Equal("req_registered_role", record.ProviderRequestId);
        Assert.Equal("chatcmpl-billing-meta-001", record.ProviderCompletionId);
        Assert.Equal(10_000, record.InputTokens); Assert.Equal(1_000, record.OutputTokens);
        Assert.Equal(4_000, record.CachedInputTokens); Assert.Equal(300, record.ReasoningTokens);
        Assert.Equal(UsageExecutionStatus.Completed, record.Status);
    }

    [Fact]
    public async Task R1_ID_StreamingHeaderReachesActualRecorder()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.EnqueueSse(OpenAIBillingResponseFixtures.StreamingFixture(), "req_r1_stream_header");
        await using var factory = CreateFactory(transport);
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("SRE");
        var context = factory.Services.GetRequiredService<UsageExecutionContext>();
        var executionId = Guid.NewGuid();
        var assignmentId = Guid.NewGuid();

        using (context.BeginScope(executionId, assignmentId))
        {
            await foreach (var _ in client.GetStreamingResponseAsync(
                [new ChatMessage(ChatRole.User, "Synthetic streaming header")],
                cancellationToken: TestContext.Current.CancellationToken))
            {
            }
        }

        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Equal(1, transport.SendCount);
        Assert.NotEqual(Guid.Empty, record.RequestId);
        Assert.Equal(executionId, record.ExecutionId);
        Assert.Equal(assignmentId, record.AssignmentId);
        Assert.Equal("SRE", record.AgentName);
        Assert.Equal("synthetic-employee-sre", record.EmployeeIdentity);
        Assert.True(record.IsStreaming);
        Assert.Equal(UsageExecutionStatus.Completed, record.Status);
        Assert.Equal("req_r1_stream_header", record.ProviderRequestId);
        Assert.NotEqual(record.ProviderCompletionId, record.ProviderRequestId);
        Assert.Equal(10_000, record.InputTokens);
        Assert.Equal(BillingEvidenceStatus.Unavailable, record.MetadataEvidence?.StreamingTerminalStatus);
    }

    [Fact]
    public async Task R1_ID_HeaderSurvivesStreamFailureAndDoesNotLeakToNextRequest()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        var calls = 0;
        transport.SetRawResponseFactory((_, _, _) =>
        {
            var first = Interlocked.Increment(ref calls) == 1;
            var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(first
                    ? "data: {not-json}\n\ndata: [DONE]\n\n"
                    : OpenAIBillingResponseFixtures.StreamingFixture(),
                    System.Text.Encoding.UTF8, "text/event-stream")
            };
            if (first)
            {
                response.Headers.TryAddWithoutValidation("x-request-id", "req_r1_failed_stream");
            }
            return Task.FromResult(response);
        });
        await using var factory = CreateFactory(transport);
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("CTO");
        var context = factory.Services.GetRequiredService<UsageExecutionContext>();
        var executionA = Guid.NewGuid();
        var executionB = Guid.NewGuid();
        var assignmentA = Guid.NewGuid();
        var assignmentB = Guid.NewGuid();

        using (context.BeginScope(executionA, assignmentA))
        {
            var error = await Record.ExceptionAsync(async () =>
            {
                await foreach (var _ in client.GetStreamingResponseAsync(
                    [new ChatMessage(ChatRole.User, "Synthetic malformed stream")],
                    cancellationToken: TestContext.Current.CancellationToken))
                {
                }
            });
            Assert.NotNull(error);
        }

        using (context.BeginScope(executionB, assignmentB))
        {
            await foreach (var _ in client.GetStreamingResponseAsync(
                [new ChatMessage(ChatRole.User, "Synthetic stream without header")],
                cancellationToken: TestContext.Current.CancellationToken))
            {
            }
        }

        var records = factory.Services.GetRequiredService<IUsageRecorder>().GetRecords();
        Assert.Equal(2, transport.SendCount);
        Assert.Equal(2, records.Count);
        var failed = Assert.Single(records, record => record.ExecutionId == executionA);
        var completed = Assert.Single(records, record => record.ExecutionId == executionB);
        Assert.Equal(assignmentA, failed.AssignmentId);
        Assert.Equal(assignmentB, completed.AssignmentId);
        Assert.Equal("CTO", failed.AgentName);
        Assert.Equal("CTO", completed.AgentName);
        Assert.Equal("synthetic-employee-cto", failed.EmployeeIdentity);
        Assert.Equal("synthetic-employee-cto", completed.EmployeeIdentity);
        Assert.True(failed.IsStreaming);
        Assert.True(completed.IsStreaming);
        Assert.Equal(UsageExecutionStatus.Failed, failed.Status);
        Assert.Equal(UsageExecutionStatus.Completed, completed.Status);
        Assert.Equal("req_r1_failed_stream", failed.ProviderRequestId);
        Assert.Null(completed.ProviderRequestId);
        Assert.NotEqual(failed.RequestId, completed.RequestId);
        Assert.False(failed.HasUsageData);
    }

    [Theory]
    [InlineData("malformed")]
    [InlineData("nonintegral")]
    [InlineData("overflow")]
    public async Task R1_InvalidNativeUsageFailsWithoutFabricatingRecordedEvidence(string scenario)
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        var usage = scenario switch
        {
            "malformed" => new { prompt_tokens = (object)"bad", completion_tokens = 1, total_tokens = 2 },
            "nonintegral" => new { prompt_tokens = (object)1.5, completion_tokens = 1, total_tokens = 2 },
            "overflow" => new { prompt_tokens = (object)long.MaxValue, completion_tokens = 1, total_tokens = 2 },
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
        transport.EnqueueJson(OpenAIBillingResponseFixtures.UsageVariant(usage), requestId: "req_bad_usage");
        await using var factory = CreateFactory(transport);
        var execution = Guid.NewGuid(); var assignment = Guid.NewGuid();
        var context = factory.Services.GetRequiredService<UsageExecutionContext>();
        using (context.BeginScope(execution, assignment))
        {
            var client = factory.Services.GetRequiredKeyedService<IChatClient>("CTO");
            var exception = await Record.ExceptionAsync(() => client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "Synthetic invalid usage")], cancellationToken: TestContext.Current.CancellationToken));
            Assert.NotNull(exception);
        }
        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Equal(1, transport.SendCount);
        Assert.Equal(execution, record.ExecutionId); Assert.Equal(assignment, record.AssignmentId);
        Assert.Equal("CTO", record.AgentName); Assert.Equal("synthetic-employee-cto", record.EmployeeIdentity); Assert.Equal(UsageExecutionStatus.Failed, record.Status);
        Assert.Equal("req_bad_usage", record.ProviderRequestId);
        Assert.False(record.HasUsageData);
        Assert.Equal(BillingEvidenceStatus.Missing, record.MetadataEvidence?.MetadataStatus);
    }

    [Fact]
    public async Task R1_NonStreamingMissingHeaderDoesNotUseCompletionId()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.SetRawResponseFactory((_, _, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent(OpenAIBillingResponseFixtures.CompleteUsageFixture(), System.Text.Encoding.UTF8, "application/json")
        }));
        await using var factory = CreateFactory(transport);
        var execution = Guid.NewGuid(); var assignment = Guid.NewGuid();
        using (factory.Services.GetRequiredService<UsageExecutionContext>().BeginScope(execution, assignment))
            await factory.Services.GetRequiredKeyedService<IChatClient>("CTO").GetResponseAsync(
                [new ChatMessage(ChatRole.User, "Synthetic headerless response")], cancellationToken: TestContext.Current.CancellationToken);
        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Equal(1, transport.SendCount); Assert.Equal(execution, record.ExecutionId); Assert.Equal(assignment, record.AssignmentId);
        Assert.Equal("CTO", record.AgentName); Assert.Equal("synthetic-employee-cto", record.EmployeeIdentity); Assert.False(record.IsStreaming);
        Assert.Equal(UsageExecutionStatus.Completed, record.Status);
        Assert.Null(record.ProviderRequestId); Assert.Equal("chatcmpl-billing-meta-001", record.ProviderCompletionId);
        Assert.Equal(10_000, record.InputTokens);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task R1_TerminalFailureOrHeaderWithoutUsagePreservesUnknownExposure(bool headersReceived)
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        transport.SetRawResponseFactory((_, _, _) =>
        {
            if (!headersReceived)
                return Task.FromException<HttpResponseMessage>(new HttpRequestException("Synthetic terminal failure"));
            var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(OpenAIBillingResponseFixtures.UsageVariant(null), System.Text.Encoding.UTF8, "application/json")
            };
            response.Headers.TryAddWithoutValidation("x-request-id", "req_no_usage");
            return Task.FromResult(response);
        });
        await using var factory = CreateFactory(transport);
        var client = factory.Services.GetRequiredKeyedService<IChatClient>("CTO");
        var error = await Record.ExceptionAsync(() => client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic unknown exposure")], cancellationToken: TestContext.Current.CancellationToken));
        if (headersReceived) Assert.Null(error); else Assert.NotNull(error);
        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Equal(1, transport.SendCount);
        Assert.Equal(headersReceived ? UsageExecutionStatus.Completed : UsageExecutionStatus.Failed, record.Status);
        Assert.Equal(headersReceived ? "req_no_usage" : null, record.ProviderRequestId);
        Assert.False(record.HasUsageData); Assert.Null(record.InputTokens); Assert.Null(record.OutputTokens);
        Assert.Equal(BillingEvidenceStatus.Missing, record.MetadataEvidence?.MetadataStatus);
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
    public async Task R2_CANCEL_001_CancellationAfterTerminalEntrySendsOnceAndRecordsCancelledUnknownUsage()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        using var terminal = new SyntheticRequestCheckpoint();
        transport.SetTerminalCheckpoint(terminal);
        transport.EnqueueJson(OpenAIBillingResponseFixtures.CompleteUsageFixture());
        await using var factory = CreateFactory(transport);

        var client = factory.Services.GetRequiredKeyedService<IChatClient>("CTO");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);

        var request = client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "R2 cancel after terminal entry")],
            cancellationToken: cancellation.Token);

        await terminal.WaitUntilEnteredAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
        cancellation.Cancel();

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await request.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken));

        Assert.NotNull(exception);
        Assert.Equal(1, transport.SendCount);
        var record = Assert.Single(factory.Services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Equal(UsageExecutionStatus.Cancelled, record.Status);
        Assert.False(record.HasUsageData);
        Assert.Null(record.InputTokens);
        Assert.Null(record.OutputTokens);
        Assert.Null(record.TotalTokens);
        var reservation = factory.Services.GetRequiredService<IBudgetReservationStore>().FindByRequestId(record.RequestId);
        Assert.NotNull(reservation);
        Assert.Equal(BudgetReservationStatus.Unresolved, reservation.Status);
        Assert.True(reservation.CurrentOutstanding > 0);
    }

    [Fact]
    public async Task R2_CANCEL_003_CancellationCleanupDoesNotContaminateSecondRequest()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        using var terminal = new SyntheticRequestCheckpoint();
        transport.SetTerminalCheckpoint(terminal);
        transport.SetRequestSpecificResponseFactory((_, body, _) =>
        {
            if (SyntheticOpenAIBillingTransport.MatchUserMarker(body, "R2 first cancelled", "R2 second clean") == "R2 second clean")
            {
                return Task.FromResult(new SyntheticBillingResponse(
                    OpenAIBillingResponseFixtures.ConcurrentUsageFixture(
                        "second request", "req_cleanup_second", 20_000, 2_000, 22_000, 8_000, 600),
                    "application/json",
                    System.Net.HttpStatusCode.OK,
                    "req_cleanup_second"));
            }

            return Task.FromResult(new SyntheticBillingResponse(
                OpenAIBillingResponseFixtures.CompleteUsageFixture(),
                "application/json",
                System.Net.HttpStatusCode.OK,
                "req_cancelled"));
        });
        await using var factory = CreateFactory(transport);

        var client = factory.Services.GetRequiredKeyedService<IChatClient>("CTO");
        using var firstCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);

        var first = client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "R2 first cancelled")],
            cancellationToken: firstCancellation.Token);

        await terminal.WaitUntilEnteredAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
        firstCancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await first.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken));

        terminal.Release();
        transport.ClearTerminalCheckpoint();
        var second = await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "R2 second clean")],
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("gpt-6-luna", second.ModelId);
        Assert.NotNull(second.Usage);
        Assert.Equal(20_000, second.Usage.InputTokenCount);
        Assert.Equal(2_000, second.Usage.OutputTokenCount);
        Assert.Equal(22_000, second.Usage.TotalTokenCount);

        var records = factory.Services.GetRequiredService<IUsageRecorder>().GetRecords();
        Assert.Equal(2, records.Count);
        Assert.Single(records, record => record.Status == UsageExecutionStatus.Cancelled);
        Assert.Single(records, record => record.Status == UsageExecutionStatus.Completed);
        Assert.Equal(2, records.Select(record => record.RequestId).Distinct().Count());
    }

    [Fact]
    public async Task R2_CANCEL_004_ConcurrentCancellationDoesNotContaminateActiveRequest()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        using var terminal = new SyntheticRequestCheckpoint();
        transport.SetTerminalCheckpoint(terminal, "R2 cancel concurrent A");
        transport.SetRequestSpecificResponseFactory((_, body, _) =>
        {
            if (SyntheticOpenAIBillingTransport.MatchUserMarker(body, "R2 cancel concurrent A", "R2 cancel concurrent B") == "R2 cancel concurrent A")
            {
                return Task.FromResult(new SyntheticBillingResponse(
                    OpenAIBillingResponseFixtures.CompleteUsageFixture(),
                    "application/json",
                    System.Net.HttpStatusCode.OK,
                    "req_cancel_concurrent_a"));
            }

            return Task.FromResult(new SyntheticBillingResponse(
                OpenAIBillingResponseFixtures.ConcurrentUsageFixture(
                    "concurrent B", "req_cancel_concurrent_b", 20_000, 2_000, 22_000, 8_000, 600),
                "application/json",
                System.Net.HttpStatusCode.OK,
                "req_cancel_concurrent_b"));
        });
        await using var factory = CreateFactory(transport);

        var client = factory.Services.GetRequiredKeyedService<IChatClient>("CTO");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);
        var cancelledTask = client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "R2 cancel concurrent A")],
            cancellationToken: cancellation.Token);

        await terminal.WaitUntilEnteredAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await cancelledTask.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken));

        var activeResponse = await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "R2 cancel concurrent B")],
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(20_000, activeResponse.Usage?.InputTokenCount);
        Assert.Equal(2_000, activeResponse.Usage?.OutputTokenCount);
        Assert.Equal(22_000, activeResponse.Usage?.TotalTokenCount);

        var records = factory.Services.GetRequiredService<IUsageRecorder>().GetRecords();
        Assert.Equal(2, records.Count);
        Assert.Single(records, record => record.Status == UsageExecutionStatus.Cancelled);
        var active = Assert.Single(records, record => record.Status == UsageExecutionStatus.Completed);
        Assert.Equal(20_000, active.InputTokens);
        Assert.Equal(2_000, active.OutputTokens);
        Assert.Equal(22_000, active.TotalTokens);
        Assert.Equal(2, records.Select(record => record.RequestId).Distinct().Count());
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
    public async Task R1_RegisteredMafToolLoopOverlapsIndependentEmployeeRequest()
    {
        using var transport = new SyntheticOpenAIBillingTransport();
        var aSecond = new SyntheticRequestCheckpoint();
        var bCheckpoint = new SyntheticRequestCheckpoint();
        var toolResults = 0;
        string? toolContent = null;
        transport.SetRequestSpecificResponseFactory(async (_, body, cancellationToken) =>
        {
            using var json = System.Text.Json.JsonDocument.Parse(body);
            var messages = json.RootElement.GetProperty("messages").EnumerateArray().ToArray();
            var markers = messages.Where(message => message.GetProperty("role").GetString() == "user")
                .Select(message => message.GetProperty("content"))
                .Where(content => content.ValueKind == System.Text.Json.JsonValueKind.String)
                .Select(content => content.GetString())
                .Where(content => content is "R1-MAF-A" or "R1-MAF-B" or "R1-MAF-C")
                .ToArray();
            if (markers.Length != 1) throw new InvalidOperationException("Expected exactly one MAF fixture marker.");
            var toolMessages = messages.Where(message => message.GetProperty("role").GetString() == "tool").ToArray();
            string response;
            string requestId;
            if (markers[0] == "R1-MAF-A" && toolMessages.Length == 0)
            {
                response = System.Text.Json.JsonSerializer.Serialize(new
                {
                    id = "completion_maf_a_001", @object = "chat.completion", created = 1767225600,
                    model = "gpt-6-luna", service_tier = "default",
                    choices = new[] { new { index = 0, message = new { role = "assistant", content = (string?)null,
                        tool_calls = new[] { new { id = "call_r1", type = "function", function = new { name = "GetOrganizationInformation", arguments = "{}" } } } }, finish_reason = "tool_calls" } },
                    usage = new { prompt_tokens = 100, completion_tokens = 10, total_tokens = 110 }
                });
                requestId = "req_maf_a_001";
            }
            else if (markers[0] == "R1-MAF-A" && toolMessages.Length == 1)
            {
                var tool = toolMessages[0];
                toolContent = tool.GetProperty("content").GetString();
                if (tool.GetProperty("tool_call_id").GetString() != "call_r1" ||
                    toolContent is null || !toolContent.Contains("AI Organization Platform", StringComparison.Ordinal))
                    throw new InvalidOperationException("Unexpected registered tool result.");
                Interlocked.Increment(ref toolResults);
                await aSecond.EnterAndWaitAsync(cancellationToken);
                response = OpenAIBillingResponseFixtures.ConcurrentUsageFixture("A complete", "completion_maf_a_002", 200, 20, 220, 40, 3);
                requestId = "req_maf_a_002";
            }
            else if (markers[0] == "R1-MAF-B" && toolMessages.Length == 0)
            {
                await bCheckpoint.EnterAndWaitAsync(cancellationToken);
                response = OpenAIBillingResponseFixtures.ConcurrentUsageFixture("B complete", "completion_maf_b_001", 300, 30, 330, 60, 6);
                requestId = "req_maf_b_001";
            }
            else if (markers[0] == "R1-MAF-C" && toolMessages.Length == 0)
            {
                response = OpenAIBillingResponseFixtures.ConcurrentUsageFixture("C complete", "completion_maf_c_001", 400, 40, 440, 80, 9);
                requestId = "req_maf_c_001";
            }
            else throw new InvalidOperationException("Unexpected MAF request shape.");
            return new SyntheticBillingResponse(response, "application/json", System.Net.HttpStatusCode.OK, requestId);
        });
        await using var factory = CreateFactory(transport);
        var context = factory.Services.GetRequiredService<UsageExecutionContext>();
        var recorder = factory.Services.GetRequiredService<IUsageRecorder>();
        var financialRecorder = factory.Services.GetRequiredService<IFinancialUsageRecorder>();
        var agent = factory.Services.GetRequiredKeyedService<AIAgent>("CTO");
        var employeeB = factory.Services.GetRequiredKeyedService<IChatClient>("SRE");
        var executionA = Guid.NewGuid();
        var executionB = Guid.NewGuid(); var assignmentB = Guid.NewGuid();
        var directory = factory.Services.GetRequiredService<EmployeeDirectory>();
        var lifecycle = factory.Services.GetRequiredService<IExecutionLifecycleStore>();
        var originA = new AdvisoryExecutionOrigin(
            LocalOperatorAuthenticationHandler.OperatorSubject,
            AdvisoryExecutionPurpose.IncidentInvestigation);
        lifecycle.Start(
            executionA,
            AdvisoryExecutionPurpose.IncidentInvestigation,
            new WorkItemSeed(directory.OrganizationId, "R1 registered MAF tool loop"),
            originA);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            async Task<AgentResponse> RunAgentAsync()
            {
                using var advisoryScope = context.BeginAdvisoryScope(executionA, originA);
                return await agent.RunAsync("R1-MAF-A", cancellationToken: timeout.Token);
            }
            async Task<ChatResponse> RunBAsync()
            {
                using var scope = context.BeginScope(executionB, assignmentB);
                return await employeeB.GetResponseAsync([new ChatMessage(ChatRole.User, "R1-MAF-B")], cancellationToken: timeout.Token);
            }
            var taskA = RunAgentAsync();
            await aSecond.WaitUntilEnteredAsync(timeout.Token);
            Assert.Equal(1, Volatile.Read(ref toolResults));
            var toolResult = JsonSerializer.Deserialize<RegisteredOrganizationToolResult>(
                Assert.IsType<string>(toolContent), new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.NotNull(toolResult);
            Assert.Equal("AI Organization Platform", toolResult.Name);
            Assert.Equal(directory.OrganizationId, toolResult.OrganizationId);
            Assert.Equal(directory.Employees.Count, toolResult.EmployeeCount);
            Assert.Equal(4, toolResult.EmployeeCount);
            Assert.Equal(
                directory.Employees.Where(employee => employee.IsActive)
                    .Select(employee => employee.AgentKey).OrderBy(key => key, StringComparer.Ordinal),
                toolResult.ActiveEmployees);
            Assert.Equal(new[] { "CTO", "QAEngineer", "SRE", "SoftwareEngineer" }, toolResult.ActiveEmployees);
            Assert.True(toolResult.ProductionDeploymentRequiresApproval);
            var taskB = RunBAsync();
            await bCheckpoint.WaitUntilEnteredAsync(timeout.Token);
            Assert.False(taskA.IsCompleted);
            Assert.False(taskB.IsCompleted);
            bCheckpoint.Release();
            await taskB.WaitAsync(timeout.Token);
            Assert.False(taskA.IsCompleted);
            aSecond.Release();
            await taskA.WaitAsync(timeout.Token);
            var records = recorder.GetRecords();
            Assert.Equal(3, transport.SendCount);
            Assert.Equal(3, records.Count);
            Assert.Equal(3, records.Select(record => record.RequestId).Distinct().Count());
            var first = Assert.Single(records, r => r.ProviderRequestId == "req_maf_a_001");
            var second = Assert.Single(records, r => r.ProviderRequestId == "req_maf_a_002");
            var independent = Assert.Single(records, r => r.ProviderRequestId == "req_maf_b_001");
            Assert.Equal("completion_maf_a_001", first.ProviderCompletionId);
            Assert.Equal("completion_maf_a_002", second.ProviderCompletionId);
            Assert.Equal("completion_maf_b_001", independent.ProviderCompletionId);
            Assert.Equal(100, first.InputTokens); Assert.Equal(10, first.OutputTokens);
            Assert.Equal(200, second.InputTokens); Assert.Equal(20, second.OutputTokens);
            Assert.Equal(300, independent.InputTokens); Assert.Equal(30, independent.OutputTokens);
            Assert.All(new[] { first, second }, r => { Assert.Equal("CTO", r.AgentName); Assert.Equal("synthetic-employee-cto", r.EmployeeIdentity); Assert.Equal(executionA, r.ExecutionId); Assert.Null(r.AssignmentId); Assert.Equal(UsageExecutionStatus.Completed, r.Status); });
            Assert.Equal("SRE", independent.AgentName); Assert.Equal("synthetic-employee-sre", independent.EmployeeIdentity); Assert.Equal(executionB, independent.ExecutionId); Assert.Equal(assignmentB, independent.AssignmentId); Assert.Equal(UsageExecutionStatus.Completed, independent.Status);
            var financialRecords = financialRecorder.GetFinancialRecords();
            Assert.Equal(3, financialRecords.Count);
            foreach (var usage in records)
            {
                var financial = Assert.Single(financialRecords, record => record.RequestId == usage.RequestId);
                Assert.Equal(usage.ExecutionId, financial.ExecutionId);
                Assert.Equal(usage.AssignmentId, financial.AssignmentId);
                Assert.Equal(usage.EmployeeIdentity, financial.EmployeeIdentity);
                Assert.Null(financial.TotalCost);
            }
            await employeeB.GetResponseAsync([new ChatMessage(ChatRole.User, "R1-MAF-C")], cancellationToken: timeout.Token);
            var subsequent = Assert.Single(recorder.GetRecords(), r => r.ProviderRequestId == "req_maf_c_001");
            Assert.NotNull(subsequent.ExecutionId);
            Assert.NotEqual(executionA, subsequent.ExecutionId);
            Assert.NotEqual(executionB, subsequent.ExecutionId);
            Assert.Null(subsequent.AssignmentId);
            var subsequentFinancial = Assert.Single(financialRecorder.GetFinancialRecords(), record => record.RequestId == subsequent.RequestId);
            Assert.Equal(subsequent.ExecutionId, subsequentFinancial.ExecutionId);
            Assert.Null(subsequentFinancial.AssignmentId);
            Assert.Null(subsequentFinancial.TotalCost);
            Assert.Equal(4, transport.SendCount); Assert.Equal(4, recorder.GetRecords().Count);
            Assert.Equal(4, financialRecorder.GetFinancialRecords().Count);
        }
        finally { aSecond.Release(); bCheckpoint.Release(); timeout.Cancel(); }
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

    [Theory]
    [InlineData("CTO")]
    [InlineData("SRE")]
    [InlineData("SoftwareEngineer")]
    [InlineData("QAEngineer")]
    public async Task RegisteredEmployeeContextBindsTrustedIdentity(
    string role)
    {
        using var transport =
            new SyntheticOpenAIBillingTransport();

        await using var factory =
            CreateFactory(transport);

        var services = factory.Services;

        var usageContext =
            services.GetRequiredService<IUsageExecutionContext>();

        var employeeContext =
            services.GetRequiredKeyedService<
                IEmployeeExecutionContext>(role);

        var executionId = Guid.NewGuid();

        var assignmentId = Guid.NewGuid();

        var origin = new AdvisoryExecutionOrigin(
            "local-human-operator",
            AdvisoryExecutionPurpose.Delegation);

        using (usageContext.BeginAdvisoryScope(
            executionId,
            origin))
        {
            using (usageContext.BeginScope(
                executionId,
                assignmentId))
            {
                var snapshot = employeeContext.Capture();

                Assert.Equal(
                    "synthetic-organization",
                    snapshot.OrganizationId);

                Assert.Equal(
                    SyntheticIntegrationTestHost.ExpectedEmployee(role),
                    snapshot.EmployeeId);

                Assert.Equal(
                    role,
                    snapshot.RegisteredAgentKey);

                Assert.Equal(
                    executionId,
                    snapshot.ExecutionId);

                Assert.Equal(
                    assignmentId,
                    snapshot.AssignmentId);

                Assert.Equal(
                    origin.InitiatingPrincipal,
                    snapshot.InitiatingPrincipal);

                Assert.Equal(
                    origin.Purpose,
                    snapshot.Purpose);

                Assert.Null(snapshot.WorkItemId);

                Assert.Null(snapshot.ResourceId);

                Assert.False(snapshot.HasResourceAuthority);
            }
        }

        Assert.Null(
            employeeContext.Capture().InitiatingPrincipal);

        Assert.Equal(0, transport.SendCount);
    }

    private sealed class MismatchedEmployeeContext
    : IEmployeeExecutionContext
    {
        public EmployeeExecutionSnapshot Capture()
        {
            return new EmployeeExecutionSnapshot(
                "synthetic-organization",
                "synthetic-employee-sre",
                "SRE",

                new ExecutionScopeSnapshot(
                    new UsageExecutionContextSnapshot(
                        Guid.NewGuid(),
                        null),

                    null));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MismatchedEmployeeContextCannotDispatch(
    bool streaming)
    {
        var ct = TestContext.Current.CancellationToken;

        using var transport =
            new SyntheticOpenAIBillingTransport();

        await using var baseFactory =
            CreateFactory(transport);

        await using var factory =
            baseFactory.WithWebHostBuilder(builder =>
            {
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAllKeyed<
                        IEmployeeExecutionContext>("CTO");

                    services.AddKeyedSingleton<
                        IEmployeeExecutionContext>(
                            "CTO",
                            (_, _) =>
                                new MismatchedEmployeeContext());
                });
            });

        var client = factory.Services
            .GetRequiredKeyedService<IChatClient>("CTO");

        var messages = new[]
        {
        new ChatMessage(
            ChatRole.User,
            "Synthetic execution context mismatch")
    };

        var exception = await Assert.ThrowsAsync<
            InvalidOperationException>(
            async () =>
            {
                if (streaming)
                {
                    await foreach (var _ in client
                        .GetStreamingResponseAsync(
                            messages,
                            cancellationToken: ct))
                    {
                    }
                }
                else
                {
                    await client.GetResponseAsync(
                        messages,
                        cancellationToken: ct);
                }
            });

        Assert.Contains(
            "Employee execution identity mismatch",
            exception.Message);

        Assert.Equal(0, transport.SendCount);
    }

    [Fact]
    public async Task ActiveWorkflowRejectsCompetingDelegation()
    {
        var ct = TestContext.Current.CancellationToken;

        using var transport =
            new SyntheticOpenAIBillingTransport();

        foreach (var role in new[]
        {
        "SRE",
        "SoftwareEngineer",
        "QAEngineer",
        "CTO"
    })
        {
            transport.EnqueueJson(
                OpenAIBillingResponseFixtures.CompleteUsageFixture(),
                requestId: $"req_lifecycle_{role}");
        }

        using var checkpoint =
            new SyntheticRequestCheckpoint();

        transport.SetTerminalCheckpoint(checkpoint);

        await using var factory =
            CreateFactory(transport, "Development");

        using var workflowClient =
            SyntheticIntegrationTestHost.CreateOperatorClient(
                factory);

        using var delegationClient =
            SyntheticIntegrationTestHost.CreateOperatorClient(
                factory);

        var firstRequest = workflowClient.PostAsJsonAsync(
            "/test/workflows/incident",
            new IncidentTestRequest(
                "Synthetic lifecycle concurrency incident"),
            ct);

        try
        {
            await checkpoint.WaitUntilEnteredAsync(ct)
                .WaitAsync(
                    TimeSpan.FromSeconds(15),
                    ct);

            Assert.Equal(1, transport.SendCount);

            var lifecycleStore = factory.Services
                .GetRequiredService<IExecutionLifecycleStore>();

            var running = Assert.Single(
                lifecycleStore.GetAll());

            Assert.Equal(
                ExecutionLifecycleStatus.Running,
                running.State.Status);

            var runningWork = lifecycleStore.GetWorkItem(running.State.ExecutionId);
            Assert.NotNull(runningWork);
            Assert.Equal(running.State.ExecutionId, runningWork.Work.Id);
            Assert.Equal(running.State.ExecutionId, runningWork.Work.ExecutionId);
            Assert.Equal("Synthetic lifecycle concurrency incident", runningWork.Work.Objective);

            using var competingResponse =
                await delegationClient.PostAsJsonAsync(
                    "/test/cto/delegate",
                    new DelegationRequest(
                        "Competing synthetic delegation"),
                    ct);

            Assert.Equal(
                HttpStatusCode.Conflict,
                competingResponse.StatusCode);

            // Competing execution must not dispatch.
            Assert.Equal(1, transport.SendCount);

            Assert.Single(lifecycleStore.GetAll());
            Assert.Equal(running.State.ExecutionId, lifecycleStore.GetAll()[0].State.ExecutionId);
            Assert.Equal(runningWork, lifecycleStore.GetWorkItem(running.State.ExecutionId));
        }
        finally
        {
            checkpoint.Release();
        }

        using var firstResponse =
            await firstRequest.WaitAsync(
                TimeSpan.FromSeconds(30),
                ct);

        Assert.Equal(
            HttpStatusCode.OK,
            firstResponse.StatusCode);

        Assert.Equal(4, transport.SendCount);

        var completed = Assert.Single(
            factory.Services
                .GetRequiredService<IExecutionLifecycleStore>()
                .GetAll());

        Assert.Equal(
            ExecutionLifecycleStatus.Completed,
            completed.State.Status);
    }
}
