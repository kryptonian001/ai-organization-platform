using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AgentEvaluationTests.Infrastructure;
using AI.Ollama;
using Agents.WebAPI.Security;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Organization.Application.Interfaces.Delegation;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Interfaces.Usage;
using Organization.Application.Runtime;
using Organization.Application.Security;
using Organization.Application.Services.Security;
using Organization.Contracts.Financial;
using Organization.Contracts.Models.Delegation;
using Organization.Contracts.Runtime;
using Organization.Contracts.Usage;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.Resources;
using Organization.Domain.Security;
using Organization.Domain.WorkItems;
using Organization.Infrastructure.Security;

namespace AgentEvaluationTests.Security;

public sealed class ExecutionGovernanceApplicationTests
{
    private static readonly PilotResourceScope ApprovedScope = new(
        "synthetic-organization",
        "site",
        "repo",
        new string('a', 40),
        "engineering",
        "qa");

    private static readonly string[] ProviderNames = ["OpenAI", "Ollama"];
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(30);

    [Theory]
    [MemberData(nameof(ProviderCases))]
    public async Task ActualScopedDelegationSupportsGovernedHumanHandoff(string provider)
    {
        var plan = CreatePlan("SRE", "SoftwareEngineer", "QAEngineer");
        await using var host = CreateHost(
            provider,
            DelegationReplies(plan, "Synthetic SRE findings", "Synthetic engineering response",
                "Synthetic QA response", "Synthetic CTO assessment"),
            ApprovedScope);
        var observedReservations = new List<BudgetReservationSnapshot>();
        var observedRequestIds = new HashSet<Guid>();
        host.SetBeforeSend(() =>
        {
            var services = host.Factory.Services;
            var lifecycle = Assert.Single(services
                .GetRequiredService<IExecutionLifecycleStore>().GetAll());
            AssertAdmittedScope(services, lifecycle.State.ExecutionId, ApprovedScope);

            if (provider == "OpenAI")
            {
                ObserveDispatchedReservation(
                    services,
                    observedRequestIds,
                    observedReservations);
            }
        });

        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(host.Factory);
        using var response = await PostAsync(
            client,
            "/test/cto/delegate",
            new DelegationRequest("Investigate the synthetic pilot incident."));
        var result = await ReadDelegationResult(response);
        var executionId = result.ExecutionId;
        var services = host.Factory.Services;
        var store = services.GetRequiredService<IExecutionLifecycleStore>();
        var lifecycle = Assert.Single(store.GetAll());
        Assert.Equal(executionId, lifecycle.State.ExecutionId);
        Assert.Equal(AdvisoryExecutionPurpose.Delegation, lifecycle.Purpose);
        Assert.Equal(LocalOperatorAuthenticationHandler.OperatorSubject,
            lifecycle.InitiatingPrincipal);
        Assert.Equal(ExecutionLifecycleStatus.Completed, lifecycle.State.Status);

        var work = store.GetWorkItem(executionId);
        Assert.NotNull(work);
        Assert.Equal(ApprovedScope.OrganizationId, work.Work.OrganizationId);
        Assert.Equal(ApprovedScope, work.Work.ResourceScope);
        Assert.Equal(executionId, work.Work.Id);
        Assert.True(work.Work.PlanRecorded);
        Assert.False(work.Work.IsAccepted);
        Assert.Equal(
            new[] { "SRE", "SoftwareEngineer", "QAEngineer" },
            work.Work.Assignments.Select(assignment => assignment.AgentKey));
        Assert.All(work.Work.Assignments, assignment =>
        {
            Assert.Equal(WorkAssignmentStatus.Completed, assignment.Status);
            Assert.Equal(services.GetRequiredService<EmployeeDirectory>()
                .RequireActive(assignment.AgentKey).Id, assignment.EmployeeId);
            Assert.Equal(services.GetRequiredService<EmployeeDirectory>()
                .RequireActive("CTO").Id, assignment.AssignedByEmployeeId);
        });

        var usage = services.GetRequiredService<IUsageRecorder>().GetRecords(executionId);
        Assert.Equal(5, host.SendCount);
        Assert.Equal(5, usage.Count);
        Assert.Equal(
            new[] { "CTO", "SRE", "SoftwareEngineer", "QAEngineer", "CTO" },
            usage.Select(record => record.AgentName));
        Assert.Equal(5, usage.Select(record => record.RequestId).Distinct().Count());
        Assert.All(usage, record =>
        {
            Assert.Equal(executionId, record.ExecutionId);
            Assert.Equal(ApprovedScope.OrganizationId, record.OrganizationIdentity);
            Assert.Equal(UsageExecutionStatus.Completed, record.Status);
            if (record.AssignmentId is Guid assignmentId)
            {
                var assignment = Assert.Single(work.Work.Assignments,
                    item => item.AssignmentId == assignmentId);
                Assert.Equal(assignment.EmployeeId, record.EmployeeIdentity);
                Assert.Equal(assignment.AgentKey, record.AgentName);
            }
            else
            {
                Assert.Equal("synthetic-employee-cto", record.EmployeeIdentity);
            }
        });

        if (provider == "OpenAI")
        {
            var financial = services.GetRequiredService<IFinancialUsageRecorder>()
                .GetFinancialRecords(executionId);
            Assert.Equal(usage.Count, financial.Count);
            Assert.Equal(usage.Count, observedReservations.Count);
            Assert.Equal(usage.Count, observedRequestIds.Count);
            foreach (var record in usage)
            {
                var cost = Assert.Single(financial, item => item.RequestId == record.RequestId);
                var reservation = services.GetRequiredService<IBudgetReservationStore>()
                    .FindByRequestId(record.RequestId)
                    ?? throw new InvalidOperationException("The dispatched reservation was not retained.");
                AssertFinancialCorrelation(record, cost, reservation);
                Assert.Equal(UsageCostStatus.UnsupportedBillingEvidence, cost.Status);
                Assert.Null(cost.TotalCost);
                Assert.Contains(observedReservations, item =>
                    item.Correlation.RequestId == record.RequestId &&
                    item.Status == BudgetReservationStatus.Dispatched);
            }
        }
        else
        {
            Assert.Null(services.GetService<IBudgetReservationStore>());
            Assert.NotNull(services.GetRequiredService<OllamaExecutionQuota>());
            Assert.Empty(services.GetRequiredService<IFinancialUsageRecorder>()
                .GetFinancialRecords(executionId));
            Assert.All(usage, record =>
            {
                Assert.Equal(OllamaPolicy.Provider, record.Provider);
                Assert.Equal(OllamaPolicy.Model, record.RequestedModel);
            });
        }

        var target = CreateTarget(executionId, ApprovedScope);
        var sendsBeforeApproval = host.SendCount;
        using var create = await PostAsync(client, "/test/approvals", target);
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var pending = await ReadApproval(create);
        Assert.Equal(HumanApprovalStatus.Pending, pending.Status);
        Assert.Equal(LocalOperatorAuthenticationHandler.OperatorSubject, pending.RequestedBy);
        Assert.Null(pending.ApprovedBy);
        Assert.Equal(target, pending.Target);

        using var prematureHandoff = await PostAsync(
            client,
            $"/test/approvals/{pending.ApprovalId}/handoff",
            target);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, prematureHandoff.StatusCode);
        Assert.Equal("ApprovalTransitionDenied", LastApprovalAuditReason(services));

        using var approve = await PostAsync(
            client,
            $"/test/approvals/{pending.ApprovalId}/approve",
            target);
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        var approved = await ReadApproval(approve);
        Assert.Equal(HumanApprovalStatus.Approved, approved.Status);
        Assert.Equal(LocalOperatorAuthenticationHandler.OperatorSubject, approved.ApprovedBy);
        Assert.Equal(pending.ActionId, approved.ActionId);

        using var handoff = await PostAsync(
            client,
            $"/test/approvals/{pending.ApprovalId}/handoff",
            target);
        Assert.Equal(HttpStatusCode.OK, handoff.StatusCode);
        var consumed = await ReadApproval(handoff);
        Assert.Equal(HumanApprovalStatus.Consumed, consumed.Status);
        Assert.Equal(pending.ActionId, consumed.ActionId);

        using var replay = await PostAsync(
            client,
            $"/test/approvals/{pending.ApprovalId}/handoff",
            target);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, replay.StatusCode);
        Assert.Equal("ApprovalTransitionDenied", LastApprovalAuditReason(services));
        Assert.Equal(sendsBeforeApproval, host.SendCount);

        var report = Assert.IsType<SecurityAuditReport>(
            services.GetRequiredService<SecurityAuditReportReader>().Get(executionId));
        Assert.True(report.JournalIntegrityVerified);
        Assert.Equal(executionId, report.ExecutionId);
        Assert.Equal(executionId, report.ExecutionAudit!.ExecutionId);
        Assert.Equal(usage.Count, report.ExecutionAudit.UsageReferences.Length);
        var approvalEntries = report.SecurityEvents
            .Where(item => item.Entry.Approval is not null)
            .ToArray();
        Assert.NotEmpty(approvalEntries);
        Assert.All(approvalEntries, item =>
        {
            Assert.Equal(pending.ApprovalId, item.Entry.InvocationId);
            Assert.Equal(pending.ApprovalId, item.Entry.Approval!.ApprovalId);
            Assert.Equal(pending.ActionId, item.Entry.Approval.ActionId);
            Assert.Equal(target, item.Entry.Approval.Target);
            Assert.Equal(target.CandidateRevision,
                item.Entry.Approval.Target.CandidateRevision);
            Assert.Equal(target.EvidenceSha256,
                item.Entry.Approval.Target.EvidenceSha256);
            Assert.Equal(LocalOperatorAuthenticationHandler.OperatorSubject,
                item.Entry.Approval.RequestedBy);
        });
        Assert.Contains(approvalEntries, item =>
            item.Entry.Outcome == ToolAuditOutcome.Completed &&
            item.Entry.Approval!.Status == HumanApprovalStatus.Pending);
        Assert.Contains(approvalEntries, item =>
            item.Entry.Outcome == ToolAuditOutcome.Completed &&
            item.Entry.Approval!.Status == HumanApprovalStatus.Approved &&
            item.Entry.Approval.ApprovedBy ==
                LocalOperatorAuthenticationHandler.OperatorSubject);
        Assert.Contains(approvalEntries, item =>
            item.Entry.Outcome == ToolAuditOutcome.Authorized &&
            item.Entry.Approval!.Status == HumanApprovalStatus.Consumed);
        Assert.True(ToolAuditEvidenceIntegrity.Verify(
            services.GetRequiredService<IToolAuditEvidenceReader>().GetEvidence()));
    }

    [Theory]
    [MemberData(nameof(ProviderCases))]
    public async Task MissingScopeDoesNotAuthorizeCallerSuppliedResources(string provider)
    {
        var plan = CreatePlan("SRE", "SoftwareEngineer", "QAEngineer");
        await using var host = CreateHost(
            provider,
            DelegationReplies(plan, "Synthetic SRE findings", "Synthetic engineering response",
                "Synthetic QA response", "Synthetic CTO assessment"));
        Assert.Null(host.Factory.Services.GetRequiredService<ApprovedPilotResources>().Scope);
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(host.Factory);
        using var response = await PostAsync(
            client,
            "/test/cto/delegate",
            new
            {
                Objective = "Investigate this advisory objective.",
                ResourceId = "repo",
                RepositoryRevision = new string('a', 40),
                Approved = true,
                ApprovedBy = LocalOperatorAuthenticationHandler.OperatorSubject
            });
        var result = await ReadDelegationResult(response);
        var services = host.Factory.Services;
        var work = services.GetRequiredService<IExecutionLifecycleStore>()
            .GetWorkItem(result.ExecutionId);
        Assert.NotNull(work);
        Assert.Null(work.Work.ResourceScope);
        Assert.Equal(ExecutionLifecycleStatus.Completed, work.Execution.State.Status);
        Assert.False(work.Work.IsAccepted);
        Assert.Equal(5, host.SendCount);

        var target = CreateTarget(result.ExecutionId, ApprovedScope);
        var sendsBeforeApproval = host.SendCount;
        using var approval = await PostAsync(client, "/test/approvals", target);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, approval.StatusCode);
        Assert.Equal("ApprovalResourceAuthorityUnavailable", LastApprovalAuditReason(services));
        Assert.Equal(sendsBeforeApproval, host.SendCount);
        Assert.Null(services.GetRequiredService<ApprovedPilotResources>().Scope);
    }

    [Theory]
    [MemberData(nameof(ProviderCases))]
    public async Task CrossOrganizationScopeIsRejectedBeforeAdmission(string provider)
    {
        var foreignScope = new PilotResourceScope(
            "synthetic-other-organization",
            ApprovedScope.WebsiteId,
            ApprovedScope.RepositoryId,
            ApprovedScope.RepositoryRevision,
            ApprovedScope.EngineerWorkspaceId,
            ApprovedScope.QaWorkspaceId);
        await using var host = CreateHost(provider, [], foreignScope);
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(host.Factory);
        using var response = await PostAsync(
            client,
            "/test/cto/delegate",
            new DelegationRequest("Investigate a valid synthetic objective."));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken)
            .WaitAsync(WaitLimit, TestContext.Current.CancellationToken));
        Assert.Equal("Resource scope organization mismatch.",
            problem.RootElement.GetProperty("detail").GetString());

        var services = host.Factory.Services;
        Assert.Empty(services.GetRequiredService<IExecutionLifecycleStore>().GetAll());
        Assert.Empty(services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Empty(services.GetRequiredService<IFinancialUsageRecorder>()
            .GetFinancialRecords());
        Assert.Equal(0, host.SendCount);
        if (provider == "OpenAI")
        {
            Assert.Empty(AllReservations(services));
        }
    }

    [Theory]
    [MemberData(nameof(ProviderCases))]
    public async Task UnauthorizedCallerCannotBindApprovedScope(string provider)
    {
        var plan = CreatePlan("SRE", "SoftwareEngineer", "QAEngineer");
        await using var host = CreateHost(
            provider,
            DelegationReplies(plan, "Synthetic SRE findings", "Synthetic engineering response",
                "Synthetic QA response", "Synthetic CTO assessment"),
            ApprovedScope);
        using var client = host.Factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false
            });
        using var response = await PostAsync(
            client,
            "/test/cto/delegate",
            new DelegationRequest("Investigate an authenticated synthetic objective."));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        var services = host.Factory.Services;
        Assert.Empty(services.GetRequiredService<IExecutionLifecycleStore>().GetAll());
        Assert.Empty(services.GetRequiredService<IUsageRecorder>().GetRecords());
        var denial = Assert.Single(services.GetRequiredService<IToolAuditJournal>()
            .GetEntries());
        Assert.Equal("LocalOperatorAuthentication", denial.ToolName);
        Assert.Equal(ToolAuditOutcome.Denied, denial.Outcome);
        Assert.Equal("AuthenticationRequired", denial.Reason);
        Assert.Null(denial.ExecutionId);
        Assert.Null(denial.OrganizationId);
        Assert.Equal(0, host.SendCount);
    }

    [Theory]
    [InlineData("OpenAI", "failed-assignment")]
    [InlineData("OpenAI", "missing-qa")]
    [InlineData("Ollama", "failed-assignment")]
    [InlineData("Ollama", "missing-qa")]
    public async Task IneligibleDelegationCannotObtainReleaseHandoff(
        string provider,
        string scenario)
    {
        var plan = scenario == "failed-assignment"
            ? CreatePlan("SRE")
            : CreatePlan("SoftwareEngineer");
        var replies = scenario == "failed-assignment"
            ? DelegationReplies(plan, "REQUEST_ESCALATION",
                firstAssessmentReply: "Synthetic CTO assessment")
            : DelegationReplies(plan, "Synthetic engineering response",
                firstAssessmentReply: "Synthetic CTO assessment");
        await using var host = CreateHost(provider, replies, ApprovedScope);
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(host.Factory);
        using var response = await PostAsync(
            client,
            "/test/cto/delegate",
            new DelegationRequest($"Synthetic ineligible handoff: {scenario}."));
        var result = await ReadDelegationResult(response);
        var services = host.Factory.Services;
        var lifecycle = Assert.Single(services.GetRequiredService<IExecutionLifecycleStore>()
            .GetAll());
        Assert.Equal(result.ExecutionId, lifecycle.State.ExecutionId);
        Assert.Equal(ApprovedScope, services.GetRequiredService<IExecutionLifecycleStore>()
            .GetWorkItem(result.ExecutionId)!.Work.ResourceScope);
        Assert.Equal(scenario == "failed-assignment"
                ? ExecutionLifecycleStatus.Failed
                : ExecutionLifecycleStatus.Completed,
            lifecycle.State.Status);
        if (scenario == "failed-assignment")
        {
            Assert.Equal("Failed", result.Status);
            Assert.Equal("Failed", Assert.Single(result.Results).Status);
        }
        else
        {
            Assert.Equal("Completed", result.Status);
            Assert.DoesNotContain(result.Plan.Assignments,
                assignment => assignment.EmployeeRole == "QAEngineer");
        }
        Assert.Equal(3, host.SendCount);

        var sendsBeforeApproval = host.SendCount;
        using var approval = await PostAsync(
            client,
            "/test/approvals",
            CreateTarget(result.ExecutionId, ApprovedScope));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, approval.StatusCode);
        Assert.Equal(scenario == "failed-assignment"
                ? "ApprovalWorkNotEligible"
                : "ApprovalRequiredRolesMissing",
            LastApprovalAuditReason(services));
        Assert.Equal(sendsBeforeApproval, host.SendCount);
    }

    [Theory]
    [MemberData(nameof(ProviderCases))]
    public async Task IncidentWorkflowRemainsAdvisoryWithoutResourceAuthority(string provider)
    {
        var replies = new[]
        {
            new ProviderReply("Synthetic SRE incident result"),
            new ProviderReply("Synthetic engineering incident result"),
            new ProviderReply("Synthetic QA incident result"),
            new ProviderReply("Synthetic CTO incident assessment")
        };
        await using var host = CreateHost(provider, replies, ApprovedScope);
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(host.Factory);
        using var response = await PostAsync(
            client,
            "/test/workflows/incident",
            new { IncidentDetails = "Synthetic incident workflow evidence." });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken));
        var executionId = payload.RootElement.GetProperty("executionId").GetGuid();
        var services = host.Factory.Services;
        var lifecycle = Assert.Single(services.GetRequiredService<IExecutionLifecycleStore>()
            .GetAll());
        Assert.Equal(executionId, lifecycle.State.ExecutionId);
        Assert.Equal(AdvisoryExecutionPurpose.IncidentInvestigation, lifecycle.Purpose);
        Assert.Equal(ExecutionLifecycleStatus.Completed, lifecycle.State.Status);
        Assert.Equal(LocalOperatorAuthenticationHandler.OperatorSubject,
            lifecycle.InitiatingPrincipal);
        var work = services.GetRequiredService<IExecutionLifecycleStore>()
            .GetWorkItem(executionId);
        Assert.NotNull(work);
        Assert.Equal("synthetic-organization", work.Work.OrganizationId);
        Assert.Null(work.Work.ResourceScope);
        Assert.Empty(work.Work.Assignments);
        Assert.False(work.Work.IsAccepted);

        var usage = services.GetRequiredService<IUsageRecorder>().GetRecords(executionId);
        Assert.Equal(4, host.SendCount);
        Assert.Equal(
            new[] { "SRE", "SoftwareEngineer", "QAEngineer", "CTO" },
            usage.Select(record => record.AgentName));
        Assert.All(usage, record =>
        {
            Assert.Equal(executionId, record.ExecutionId);
            Assert.Null(record.AssignmentId);
            Assert.Equal("synthetic-organization", record.OrganizationIdentity);
            Assert.Equal(SyntheticIntegrationTestHost.ExpectedEmployee(record.AgentName),
                record.EmployeeIdentity);
            if (provider == "Ollama")
            {
                Assert.Equal(OllamaPolicy.Provider, record.Provider);
                Assert.Equal(OllamaPolicy.Model, record.RequestedModel);
            }
        });

        var sendsBeforeApproval = host.SendCount;
        using var approval = await PostAsync(
            client,
            "/test/approvals",
            CreateTarget(executionId, ApprovedScope));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, approval.StatusCode);
        Assert.Equal("ApprovalWorkNotEligible", LastApprovalAuditReason(services));
        Assert.Equal(sendsBeforeApproval, host.SendCount);
    }

    [Fact]
    public async Task FinancialAdmissionDenialPreventsGovernedDispatch()
    {
        var plan = CreatePlan("SRE", "SoftwareEngineer", "QAEngineer");
        await using var host = CreateHost(
            "OpenAI",
            DelegationReplies(plan, "Synthetic SRE findings", "Synthetic engineering response",
                "Synthetic QA response", "Synthetic CTO assessment"),
            ApprovedScope,
            employeeAllocation: 0.000001m);
        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(host.Factory);
        using var response = await PostAsync(
            client,
            "/test/cto/delegate",
            new DelegationRequest("Investigate a valid financial-boundary objective."));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken)
            .WaitAsync(WaitLimit, TestContext.Current.CancellationToken));
        Assert.Equal("Provider request rejected: Financial reservation was not created.",
            problem.RootElement.GetProperty("detail").GetString());
        Assert.Equal(0, host.SendCount);

        var services = host.Factory.Services;
        var lifecycle = Assert.Single(services.GetRequiredService<IExecutionLifecycleStore>()
            .GetAll());
        Assert.Equal(ExecutionLifecycleStatus.Failed, lifecycle.State.Status);
        Assert.Equal(LocalOperatorAuthenticationHandler.OperatorSubject,
            lifecycle.InitiatingPrincipal);
        var work = services.GetRequiredService<IExecutionLifecycleStore>()
            .GetWorkItem(lifecycle.State.ExecutionId);
        Assert.NotNull(work);
        Assert.Equal(ApprovedScope, work.Work.ResourceScope);
        var failedAttempt = Assert.Single(
            services.GetRequiredService<IUsageRecorder>().GetRecords());
        Assert.Equal(lifecycle.State.ExecutionId, failedAttempt.ExecutionId);
        Assert.Equal("CTO", failedAttempt.AgentName);
        Assert.Equal(UsageExecutionStatus.Failed, failedAttempt.Status);
        Assert.False(failedAttempt.HasUsageData);
        var financialAttempt = Assert.Single(
            services.GetRequiredService<IFinancialUsageRecorder>()
                .GetFinancialRecords());
        Assert.Equal(failedAttempt.RequestId, financialAttempt.RequestId);
        Assert.Equal(UsageCostStatus.Unknown, financialAttempt.Status);
        Assert.Null(financialAttempt.TotalCost);
        Assert.DoesNotContain(AllReservations(services),
            reservation => reservation.DispatchAuthorizedAtUtc is not null);

        using var approval = await PostAsync(
            client,
            "/test/approvals",
            CreateTarget(lifecycle.State.ExecutionId, ApprovedScope));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, approval.StatusCode);
        Assert.Equal("ApprovalWorkNotEligible", LastApprovalAuditReason(services));
        Assert.Equal(0, host.SendCount);
    }

    [Theory]
    [MemberData(nameof(ProviderCases))]
    public async Task ActualCtoToolLoopPreservesGovernance(string provider)
    {
        var plan = CreatePlan("SRE", "SoftwareEngineer", "QAEngineer");
        var replies = DelegationReplies(
            plan,
            "Synthetic SRE findings",
            "Synthetic engineering response",
            "Synthetic QA response",
            "Synthetic CTO assessment before tool",
            "Synthetic CTO assessment after tool",
            includeOrganizationToolCall: true);
        await using var host = CreateHost(provider, replies, ApprovedScope);
        var observedReservations = new List<BudgetReservationSnapshot>();
        var observedRequestIds = new HashSet<Guid>();
        host.SetBeforeSend(() =>
        {
            var services = host.Factory.Services;
            var lifecycle = Assert.Single(services
                .GetRequiredService<IExecutionLifecycleStore>().GetAll());
            AssertAdmittedScope(services, lifecycle.State.ExecutionId, ApprovedScope);
            if (provider == "OpenAI")
            {
                ObserveDispatchedReservation(
                    services,
                    observedRequestIds,
                    observedReservations);
            }
        });

        using var client = SyntheticIntegrationTestHost.CreateOperatorClient(host.Factory);
        using var response = await PostAsync(
            client,
            "/test/cto/delegate",
            new DelegationRequest("Investigate a synthetic incident and assess the organization."));
        var result = await ReadDelegationResult(response);
        var services = host.Factory.Services;
        var executionId = result.ExecutionId;
        var store = services.GetRequiredService<IExecutionLifecycleStore>();
        var lifecycleResult = Assert.Single(store.GetAll());
        Assert.Equal(ExecutionLifecycleStatus.Completed, lifecycleResult.State.Status);
        var work = store.GetWorkItem(executionId);
        Assert.NotNull(work);
        Assert.Equal(ApprovedScope, work.Work.ResourceScope);
        Assert.All(work.Work.Assignments, assignment =>
            Assert.Equal(WorkAssignmentStatus.Completed, assignment.Status));

        var usage = services.GetRequiredService<IUsageRecorder>().GetRecords(executionId);
        Assert.Equal(6, host.SendCount);
        Assert.Equal(6, usage.Count);
        Assert.Equal(6, usage.Select(record => record.RequestId).Distinct().Count());
        Assert.Equal(
            new[] { "CTO", "SRE", "SoftwareEngineer", "QAEngineer", "CTO", "CTO" },
            usage.Select(record => record.AgentName));
        Assert.All(usage, record =>
        {
            Assert.Equal(executionId, record.ExecutionId);
            Assert.Equal(ApprovedScope.OrganizationId, record.OrganizationIdentity);
            Assert.Equal(UsageExecutionStatus.Completed, record.Status);
        });
        Assert.All(usage.Where(record => record.AgentName == "CTO"), record =>
        {
            Assert.Null(record.AssignmentId);
            Assert.Equal("synthetic-employee-cto", record.EmployeeIdentity);
        });
        foreach (var record in usage.Where(record => record.AssignmentId is not null))
        {
            var assignment = Assert.Single(work.Work.Assignments,
                item => item.AssignmentId == record.AssignmentId);
            Assert.Equal(assignment.EmployeeId, record.EmployeeIdentity);
            Assert.Equal(assignment.AgentKey, record.AgentName);
        }
        AssertProviderToolInventory(host.RequestBodies, provider);

        var journal = services.GetRequiredService<IToolAuditJournal>();
        var toolEntries = journal.GetEntries()
            .Where(entry => entry.ToolName == "GetOrganizationInformation")
            .ToArray();
        Assert.Equal(2, toolEntries.Length);
        Assert.Equal(toolEntries[0].InvocationId, toolEntries[1].InvocationId);
        Assert.Contains(toolEntries, entry =>
            entry.Outcome == ToolAuditOutcome.Authorized && entry.Reason == "PolicyAllowed");
        Assert.Contains(toolEntries, entry =>
            entry.Outcome == ToolAuditOutcome.Completed && entry.Reason == "ReadCompleted");
        Assert.All(toolEntries, entry =>
        {
            Assert.Equal("synthetic-organization", entry.OrganizationId);
            Assert.Equal("synthetic-employee-cto", entry.EmployeeId);
            Assert.Equal("CTO", entry.AgentKey);
            Assert.Equal(executionId, entry.ExecutionId);
            Assert.Null(entry.AssignmentId);
        });

        if (provider == "OpenAI")
        {
            var financial = services.GetRequiredService<IFinancialUsageRecorder>()
                .GetFinancialRecords(executionId);
            Assert.Equal(usage.Count, financial.Count);
            Assert.Equal(usage.Count, observedReservations.Count);
            Assert.Equal(usage.Count, observedRequestIds.Count);
            foreach (var record in usage)
            {
                var cost = Assert.Single(financial, item => item.RequestId == record.RequestId);
                var reservation = services.GetRequiredService<IBudgetReservationStore>()
                    .FindByRequestId(record.RequestId)
                    ?? throw new InvalidOperationException("The dispatched reservation was not retained.");
                AssertFinancialCorrelation(record, cost, reservation);
                Assert.Equal(UsageCostStatus.UnsupportedBillingEvidence, cost.Status);
                Assert.Null(cost.TotalCost);
            }
        }
        else
        {
            Assert.Null(services.GetService<IBudgetReservationStore>());
            Assert.NotNull(services.GetRequiredService<OllamaExecutionQuota>());
            Assert.True(host.SendCount <= OllamaPolicy.MaximumRequestsPerExecution);
            Assert.Empty(services.GetRequiredService<IFinancialUsageRecorder>()
                .GetFinancialRecords(executionId));
        }

        var report = Assert.IsType<SecurityAuditReport>(
            services.GetRequiredService<SecurityAuditReportReader>().Get(executionId));
        Assert.True(report.JournalIntegrityVerified);
        Assert.Equal(executionId, report.ExecutionAudit!.ExecutionId);
        Assert.Equal(usage.Count, report.ExecutionAudit.UsageReferences.Length);
        Assert.Contains(report.SecurityEvents, item =>
            item.Entry.ToolName == "GetOrganizationInformation" &&
            item.Entry.Outcome == ToolAuditOutcome.Authorized &&
            item.Entry.ExecutionId == executionId);
        Assert.True(ToolAuditEvidenceIntegrity.Verify(
            services.GetRequiredService<IToolAuditEvidenceReader>().GetEvidence()));
    }

    public static TheoryData<string> ProviderCases
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var provider in ProviderNames)
            {
                data.Add(provider);
            }

            return data;
        }
    }

    private static TestHost CreateHost(
        string provider,
        IEnumerable<ProviderReply> replies,
        PilotResourceScope? scope = null,
        decimal employeeAllocation = 2500m)
    {
        if (provider == "Ollama")
        {
            var queue = new Queue<ProviderReply>(replies);
            Action? beforeSend = null;
            var terminal = new SyntheticOllamaTerminalHandler((_, cancellationToken) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                beforeSend?.Invoke();
                var reply = queue.Dequeue();
                return Task.FromResult(reply.IsToolCall
                    ? SyntheticOllamaResponses.ToolCall("GetOrganizationInformation")
                    : SyntheticOllamaResponses.Completion(reply.Content));
            });
            var parent = OllamaTestHost.Create(
                "Development",
                OllamaTestHost.LocalSettings(),
                terminal);
            var factory = scope is null
                ? parent
                : parent.WithWebHostBuilder(builder =>
                    builder.ConfigureTestServices(services =>
                        RegisterApprovedScope(services, scope)));
            OllamaTestHost.RequireSyntheticClients(factory.Services, terminal);
            AssertActualGovernanceComposition(factory.Services);
            return new TestHost(factory, parent, terminal, null,
                action => beforeSend = action);
        }

        if (provider != "OpenAI")
        {
            throw new ArgumentOutOfRangeException(nameof(provider));
        }

        var transport = new SyntheticOpenAIBillingTransport();
        foreach (var reply in replies)
        {
            transport.EnqueueJson(
                reply.IsToolCall
                    ? OpenAIToolCall("GetOrganizationInformation")
                    : SyntheticOpenAIResponses.Completion(content: reply.Content),
                requestId: $"run010-{Guid.NewGuid():N}");
        }
        var openAiSettings = SyntheticIntegrationTestHost.CreateSettings();
        openAiSettings["Inference:Provider"] = "OpenAI";
        Action? openAiBeforeSend = null;
        transport.SetBeforeSend((_, _) => openAiBeforeSend?.Invoke());
        var openAiFactory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("Inference:Provider", "OpenAI");
                SyntheticIntegrationTestHost.Configure(
                    builder,
                    "Development",
                    openAiSettings);
                builder.ConfigureTestServices(services =>
                {
                    SyntheticIntegrationTestHost.RegisterSyntheticFinancialAuthority(
                        services,
                        openAiSettings,
                        employeeAllocation: employeeAllocation);
                    SyntheticIntegrationTestHost.RegisterTerminalHandler(
                        services,
                        transport);
                    if (scope is not null)
                    {
                        RegisterApprovedScope(services, scope);
                    }
                });
            });
        AssertActualGovernanceComposition(openAiFactory.Services);
        return new TestHost(openAiFactory, null, null, transport,
            action => openAiBeforeSend = action);
    }

    private static void AssertActualGovernanceComposition(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var delegation = Assert.Single(
            scope.ServiceProvider.GetServices<IDelegationService>());
        Assert.IsType<AuthenticatedDelegationService>(delegation);
        foreach (var role in new[] { "CTO", "SRE", "SoftwareEngineer", "QAEngineer" })
        {
            Assert.NotNull(services.GetRequiredKeyedService<AIAgent>(role));
        }
    }

    private static void RegisterApprovedScope(
        IServiceCollection services,
        PilotResourceScope scope)
    {
        services.RemoveAll<ApprovedPilotResources>();
        services.AddSingleton(new ApprovedPilotResources(scope));
    }

    private static void AssertAdmittedScope(
        IServiceProvider services,
        Guid executionId,
        PilotResourceScope expectedScope)
    {
        var lifecycle = Assert.Single(services.GetRequiredService<IExecutionLifecycleStore>()
            .GetAll());
        Assert.Equal(executionId, lifecycle.State.ExecutionId);
        Assert.Equal(AdvisoryExecutionPurpose.Delegation, lifecycle.Purpose);
        Assert.Equal(LocalOperatorAuthenticationHandler.OperatorSubject,
            lifecycle.InitiatingPrincipal);
        var work = services.GetRequiredService<IExecutionLifecycleStore>()
            .GetWorkItem(executionId);
        Assert.NotNull(work);
        Assert.Equal(expectedScope, work.Work.ResourceScope);
        Assert.Equal(executionId, work.Work.Id);
        Assert.Equal(expectedScope.OrganizationId, work.Work.OrganizationId);
    }

    private static void ObserveDispatchedReservation(
        IServiceProvider services,
        ISet<Guid> observedRequestIds,
        ICollection<BudgetReservationSnapshot> observed)
    {
        var store = services.GetRequiredService<IBudgetReservationStore>();
        var period = BudgetPeriod.FromUtc(
            services.GetRequiredService<TimeProvider>().GetUtcNow());
        var employees = new[]
        {
            "synthetic-employee-cto",
            "synthetic-employee-sre",
            "synthetic-employee-software",
            "synthetic-employee-qa"
        };
        var candidates = employees
            .SelectMany(employee => store.GetSnapshot(
                "synthetic-organization", employee, period).Reservations)
            .Where(reservation =>
                !observedRequestIds.Contains(reservation.Correlation.RequestId) &&
                reservation.DispatchAuthorizedAtUtc is not null)
            .ToArray();
        var dispatched = Assert.Single(candidates);
        Assert.Equal(BudgetReservationStatus.Dispatched, dispatched.Status);
        Assert.NotNull(dispatched.AuthorizationConsumption);
        Assert.NotNull(dispatched.DispatchAuthorizedAtUtc);
        Assert.True(dispatched.CurrentOutstanding > 0m);
        Assert.Equal(
            SyntheticIntegrationTestHost.ExpectedEmployee(
                dispatched.Correlation.RegisteredAgentKey),
            dispatched.Correlation.EmployeeId);
        Assert.NotEqual(Guid.Empty, dispatched.Correlation.ExecutionId);
        observedRequestIds.Add(dispatched.Correlation.RequestId);
        observed.Add(dispatched);
    }

    private static IEnumerable<BudgetReservationSnapshot> AllReservations(
        IServiceProvider services)
    {
        var store = services.GetRequiredService<IBudgetReservationStore>();
        var period = BudgetPeriod.FromUtc(
            services.GetRequiredService<TimeProvider>().GetUtcNow());
        return new[]
            {
                "synthetic-employee-cto",
                "synthetic-employee-sre",
                "synthetic-employee-software",
                "synthetic-employee-qa"
            }
            .SelectMany(employee => store.GetSnapshot(
                "synthetic-organization", employee, period).Reservations)
            .ToArray();
    }

    private static void AssertFinancialCorrelation(
        TokenUsageRecord usage,
        UsageCostRecord cost,
        BudgetReservationSnapshot reservation)
    {
        Assert.Equal(usage.RequestId, cost.RequestId);
        Assert.Equal(usage.ExecutionId, cost.ExecutionId);
        Assert.Equal(usage.AssignmentId, cost.AssignmentId);
        Assert.Equal(usage.EmployeeIdentity, cost.EmployeeIdentity);
        Assert.Equal(usage.OrganizationIdentity, cost.OrganizationIdentity);
        Assert.Equal(usage.RequestId, reservation.Correlation.RequestId);
        Assert.Equal(usage.ExecutionId, reservation.Correlation.ExecutionId);
        Assert.Equal(usage.AssignmentId, reservation.Correlation.AssignmentId);
        Assert.Equal(usage.EmployeeIdentity, reservation.Correlation.EmployeeId);
        Assert.Equal(usage.AgentName, reservation.Correlation.RegisteredAgentKey);
        Assert.Equal(BudgetReservationStatus.Unresolved, reservation.Status);
        Assert.True(reservation.CurrentOutstanding > 0m);
        Assert.NotNull(reservation.AuthorizationConsumption);
        Assert.NotNull(reservation.DispatchAuthorizedAtUtc);
    }

    private static void AssertProviderToolInventory(
        IReadOnlyList<string> requestBodies,
        string provider)
    {
        Assert.Contains(provider, ProviderNames);
        var ctoRequests = new[] { 0, 4, 5 };
        foreach (var index in ctoRequests)
        {
            using var request = JsonDocument.Parse(requestBodies[index]);
            var names = request.RootElement.GetProperty("tools")
                .EnumerateArray()
                .Select(tool => tool.GetProperty("function")
                    .GetProperty("name").GetString())
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(
                new[] { "GetEmployeeInformation", "GetOrganizationInformation" },
                names);
            Assert.DoesNotContain(names, name => name is null ||
                name.Contains("deploy", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("credential", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("shell", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("workspace", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("approval", StringComparison.OrdinalIgnoreCase));
        }
    }

    private static DelegationPlan CreatePlan(params string[] roles) => new(
        "Investigate a synthetic website incident",
        "Perform bounded advisory work in legitimate employee sequence.",
        true,
        roles.Select((role, index) => new EmployeeAssignment(
            index + 1,
            role,
            $"Synthetic {role} task",
            $"Perform the bounded {role} investigation.",
            ["Record deterministic findings"],
            ["Do not modify production or release code"])).ToArray());

    private static ProviderReply[] DelegationReplies(
        DelegationPlan plan,
        string firstAssignmentReply,
        string? secondAssignmentReply = null,
        string? thirdAssignmentReply = null,
        string? firstAssessmentReply = null,
        string? secondAssessmentReply = null,
        bool includeOrganizationToolCall = false)
    {
        var replies = new List<ProviderReply>
        {
            new(JsonSerializer.Serialize(plan))
        };
        if (firstAssignmentReply is not null)
        {
            replies.Add(new ProviderReply(firstAssignmentReply));
        }
        if (secondAssignmentReply is not null)
        {
            replies.Add(new ProviderReply(secondAssignmentReply));
        }
        if (thirdAssignmentReply is not null)
        {
            replies.Add(new ProviderReply(thirdAssignmentReply));
        }
        if (includeOrganizationToolCall)
        {
            replies.Add(new ProviderReply(string.Empty, IsToolCall: true));
            replies.Add(new ProviderReply(secondAssessmentReply ??
                "Synthetic CTO assessment after tool"));
        }
        else
        {
            replies.Add(new ProviderReply(firstAssessmentReply ??
                "Synthetic CTO assessment"));
        }

        return replies.ToArray();
    }

    private static HumanApprovalTarget CreateTarget(
        Guid executionId,
        PilotResourceScope scope) => new(
            HumanApprovalTarget.ReleaseHandoffAction,
            scope.OrganizationId,
            executionId,
            scope.RepositoryId,
            scope.RepositoryRevision,
            new string('b', 40),
            new string('c', 64));

    private static async Task<HttpResponseMessage> PostAsync(
        HttpClient client,
        string path,
        object body) => await client.PostAsJsonAsync(
            path,
            body,
            TestContext.Current.CancellationToken)
        .WaitAsync(WaitLimit, TestContext.Current.CancellationToken);

    private static async Task<DelegationResult> ReadDelegationResult(
        HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken)
            .WaitAsync(WaitLimit, TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        var result = JsonSerializer.Deserialize<DelegationResult>(
            body,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return Assert.IsType<DelegationResult>(result);
    }

    private static async Task<HumanApproval> ReadApproval(
        HttpResponseMessage response)
    {
        var approval = await response.Content.ReadFromJsonAsync<HumanApproval>(
            TestContext.Current.CancellationToken)
            .WaitAsync(WaitLimit, TestContext.Current.CancellationToken);
        return Assert.IsType<HumanApproval>(approval);
    }

    private static string LastApprovalAuditReason(IServiceProvider services) =>
        services.GetRequiredService<IToolAuditJournal>().GetEntries()
            .Last(entry => entry.ToolName == "HumanApproval")
            .Reason;

    private static string OpenAIToolCall(string functionName) =>
        JsonSerializer.Serialize(new
        {
            id = "chatcmpl-run010-tool",
            @object = "chat.completion",
            created = 1767225600,
            model = "gpt-6-luna",
            service_tier = "default",
            choices = new[]
            {
                new
                {
                    index = 0,
                    message = new
                    {
                        role = "assistant",
                        content = (string?)null,
                        tool_calls = new[]
                        {
                            new
                            {
                                id = "call-run010-organization",
                                type = "function",
                                function = new { name = functionName, arguments = "{}" }
                            }
                        }
                    },
                    finish_reason = "tool_calls"
                }
            },
            usage = new { prompt_tokens = 1000, completion_tokens = 500, total_tokens = 1500 }
        });

    private sealed record ProviderReply(string Content, bool IsToolCall = false);

    private sealed class TestHost(
        WebApplicationFactory<Program> factory,
        WebApplicationFactory<Program>? parent,
        SyntheticOllamaTerminalHandler? ollama,
        SyntheticOpenAIBillingTransport? openAi,
        Action<Action> registerBeforeSend) : IAsyncDisposable
    {
        private Action? _beforeSend;

        public WebApplicationFactory<Program> Factory { get; } = factory;

        public int SendCount => openAi?.SendCount ?? ollama?.SendCount ?? 0;

        public IReadOnlyList<string> RequestBodies => openAi is not null
            ? openAi.Requests
            : ollama!.Requests.Select(request => request.Body).ToArray();

        public void SetBeforeSend(Action action)
        {
            _beforeSend = action;
            registerBeforeSend(() => _beforeSend?.Invoke());
        }

        public async ValueTask DisposeAsync()
        {
            await Factory.DisposeAsync();
            if (parent is not null && !ReferenceEquals(parent, Factory))
            {
                await parent.DisposeAsync();
            }

            ollama?.Dispose();
            openAi?.Dispose();
        }
    }
}
