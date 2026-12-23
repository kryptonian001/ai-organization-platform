using System.Collections.Immutable;
using AgentEvaluationTests.Infrastructure;
using Agents.Runtime.Context;
using Agents.WebAPI.Security;
using AI.Ollama;
using AI.Ollama.Transport;
using Microsoft.Extensions.AI;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Runtime;
using Organization.Contracts.Financial;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.WorkItems;
using Organization.Infrastructure.Runtime;
using Xunit;

namespace AgentEvaluationTests.Security;

public sealed class OllamaExecutionAdmissionTests
{
    private const string Operator = "local-human-operator";
    private const string Organization = "synthetic-organization";

    [Theory]
    [InlineData("unscoped")]
    [InlineData("unauthenticated-origin")]
    [InlineData("unknown-execution")]
    [InlineData("mismatched-organization")]
    [InlineData("non-running")]
    public async Task InvalidExecutionContextsAreRejectedBeforeDispatch(string scenario)
    {
        var executionId = Guid.NewGuid();
        var store = new InMemoryExecutionLifecycleStore(TimeProvider.System);
        var purpose = AdvisoryExecutionPurpose.IncidentInvestigation;
        var origin = new AdvisoryExecutionOrigin(Operator, purpose);
        var employee = new SyntheticEmployeeDirectoryStore().Load()
            .RequireActive("CTO");
        Guid? contextExecutionId = executionId;
        string? initiatingPrincipal = Operator;
        var contextOrganization = Organization;
        var lifecycleOrganization = Organization;

        switch (scenario)
        {
            case "unscoped":
                contextExecutionId = null;
                break;
            case "unauthenticated-origin":
                initiatingPrincipal = null;
                break;
            case "mismatched-organization":
                contextOrganization = "other-organization";
                break;
        }

        if (scenario != "unknown-execution")
        {
            store.Start(
                executionId,
                purpose,
                new WorkItemSeed(lifecycleOrganization, "Synthetic incident"),
                origin);
        }

        if (scenario == "non-running")
        {
            store.Transition(
                executionId,
                ExecutionLifecycleStatus.Completed,
                ExecutionLifecycleReason.AdvisoryCompleted);
        }

        var snapshot = Snapshot(
            contextOrganization,
            employee.Id,
            employee.AgentKey,
            contextExecutionId,
            assignmentId: null,
            initiatingPrincipal is null
                ? null
                : new AdvisoryExecutionOrigin(initiatingPrincipal, purpose));
        await AssertRejected(store, snapshot);
    }

    [Fact]
    public async Task InactiveRegisteredEmployeeIsRejectedBeforeDispatch()
    {
        var sourceDirectory = new SyntheticEmployeeDirectoryStore().Load();
        var inactiveEmployees = sourceDirectory.Employees
            .Select(employee => employee.Role == EmployeeRole.CTO
                ? new Employee(
                    employee.Id,
                    employee.Role,
                    false,
                    employee.ConfiguredCapabilities)
                : employee)
            .ToArray();
        var directory = new EmployeeDirectory(Organization, inactiveEmployees);
        var executionId = Guid.NewGuid();
        var purpose = AdvisoryExecutionPurpose.IncidentInvestigation;
        var origin = new AdvisoryExecutionOrigin(Operator, purpose);
        var store = StartStore(executionId, purpose, Organization, origin);
        var usageContext = new UsageExecutionContext();
        using var scope = usageContext.BeginAdvisoryScope(executionId, origin);
        var employeeContext = new DirectoryEmployeeExecutionContext(
            directory,
            usageContext,
            "CTO");
        var admission = new OllamaExecutionAdmission(employeeContext, store);
        using var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(SyntheticOllamaResponses.Completion()));
        using var client = new OllamaChatClient(
            admission.Authorize,
            new OllamaExecutionQuota(),
            terminal);

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Inactive employee must not dispatch")],
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(0, terminal.SendCount);
    }

    [Fact]
    public async Task CtoPlanningAndMatchingRunningEmployeeAssignmentAreAdmitted()
    {
        var ctoExecution = Guid.NewGuid();
        var ctoStore = StartStore(
            ctoExecution,
            AdvisoryExecutionPurpose.Delegation,
            Organization,
            new AdvisoryExecutionOrigin(Operator, AdvisoryExecutionPurpose.Delegation));
        var cto = new SyntheticEmployeeDirectoryStore().Load()
            .RequireActive("CTO");
        var ctoSnapshot = Snapshot(
            Organization,
            cto.Id,
            cto.AgentKey,
            ctoExecution,
            null,
            new AdvisoryExecutionOrigin(
                Operator,
                AdvisoryExecutionPurpose.Delegation));
        await AssertAdmitted(ctoStore, ctoSnapshot);

        var assignmentExecution = Guid.NewGuid();
        var assignmentStore = StartStore(
            assignmentExecution,
            AdvisoryExecutionPurpose.Delegation,
            Organization,
            new AdvisoryExecutionOrigin(Operator, AdvisoryExecutionPurpose.Delegation));
        var sre = new SyntheticEmployeeDirectoryStore().Load()
            .RequireActive("SRE");
        var assignment = CreateSreAssignment(sre);
        assignmentStore.RecordPlan(assignmentExecution, [assignment]);
        assignmentStore.StartAssignment(
            assignmentExecution,
            assignment.AssignmentId);
        var assignmentSnapshot = Snapshot(
            Organization,
            sre.Id,
            sre.AgentKey,
            assignmentExecution,
            assignment.AssignmentId,
            new AdvisoryExecutionOrigin(
                Operator,
                AdvisoryExecutionPurpose.Delegation));
        await AssertAdmitted(assignmentStore, assignmentSnapshot);
    }

    [Theory]
    [InlineData("all-assignments-completed")]
    [InlineData("early-assignment-failure")]
    [InlineData("empty-recorded-plan")]
    public async Task CtoFinalAssessmentIsAdmittedForTerminalPlanState(
        string scenario)
    {
        var executionId = Guid.NewGuid();
        var purpose = AdvisoryExecutionPurpose.Delegation;
        var origin = new AdvisoryExecutionOrigin(Operator, purpose);
        var store = StartStore(executionId, purpose, Organization, origin);
        var directory = new SyntheticEmployeeDirectoryStore().Load();
        var cto = directory.RequireActive("CTO");
        var sre = directory.RequireActive("SRE");

        switch (scenario)
        {
            case "all-assignments-completed":
                var completedSre = CreateAssignment(sre, 1);
                var completedEngineer = CreateAssignment(
                    directory.RequireActive("SoftwareEngineer"),
                    2);
                store.RecordPlan(
                    executionId,
                    [completedSre, completedEngineer]);

                foreach (var assignment in new[]
                    { completedSre, completedEngineer })
                {
                    store.StartAssignment(executionId, assignment.AssignmentId);
                    store.FinishAssignment(
                        executionId,
                        assignment.AssignmentId,
                        WorkAssignmentStatus.Completed);
                }
                break;

            case "early-assignment-failure":
                var failedAssignment = CreateAssignment(sre, 1);
                var remainingAssignment = CreateAssignment(
                    directory.RequireActive("SoftwareEngineer"),
                    2);
                store.RecordPlan(
                    executionId,
                    [failedAssignment, remainingAssignment]);
                store.StartAssignment(executionId, failedAssignment.AssignmentId);
                store.FinishAssignment(
                    executionId,
                    failedAssignment.AssignmentId,
                    WorkAssignmentStatus.Failed);
                break;

            case "empty-recorded-plan":
                store.RecordPlan(executionId, []);
                break;
        }

        var snapshot = Snapshot(
            Organization,
            cto.Id,
            cto.AgentKey,
            executionId,
            assignmentId: null,
            origin);
        await AssertAdmitted(store, snapshot);
    }

    [Theory]
    [InlineData("running-assignment")]
    [InlineData("before-assignment-begin")]
    [InlineData("non-cto-assessment")]
    public async Task CtoFinalAssessmentIsRejectedForIncompleteOrUnauthorizedContext(
        string scenario)
    {
        var executionId = Guid.NewGuid();
        var purpose = AdvisoryExecutionPurpose.Delegation;
        var origin = new AdvisoryExecutionOrigin(Operator, purpose);
        var store = StartStore(executionId, purpose, Organization, origin);
        var directory = new SyntheticEmployeeDirectoryStore().Load();
        var cto = directory.RequireActive("CTO");
        var sre = directory.RequireActive("SRE");
        var employeeId = cto.Id;
        var agentKey = cto.AgentKey;

        switch (scenario)
        {
            case "running-assignment":
                var runningAssignment = CreateAssignment(sre, 1);
                store.RecordPlan(executionId, [runningAssignment]);
                store.StartAssignment(executionId, runningAssignment.AssignmentId);
                break;

            case "before-assignment-begin":
                store.RecordPlan(executionId, [CreateAssignment(sre, 1)]);
                break;

            case "non-cto-assessment":
                var completedAssignment = CreateAssignment(sre, 1);
                store.RecordPlan(executionId, [completedAssignment]);
                store.StartAssignment(executionId, completedAssignment.AssignmentId);
                store.FinishAssignment(
                    executionId,
                    completedAssignment.AssignmentId,
                    WorkAssignmentStatus.Completed);
                employeeId = sre.Id;
                agentKey = sre.AgentKey;
                break;
        }

        var snapshot = Snapshot(
            Organization,
            employeeId,
            agentKey,
            executionId,
            assignmentId: null,
            origin);
        await AssertRejected(store, snapshot);
    }

    [Theory]
    [InlineData("mismatched-employee")]
    [InlineData("mismatched-agent-key")]
    [InlineData("completed-assignment")]
    [InlineData("unknown-assignment")]
    [InlineData("unassigned-non-cto")]
    [InlineData("unassigned-after-plan")]
    public async Task InvalidDelegationIdentityOrAssignmentIsRejectedBeforeDispatch(
        string scenario)
    {
        var executionId = Guid.NewGuid();
        var purpose = AdvisoryExecutionPurpose.Delegation;
        var origin = new AdvisoryExecutionOrigin(Operator, purpose);
        var store = StartStore(executionId, purpose, Organization, origin);
        var directory = new SyntheticEmployeeDirectoryStore().Load();
        var cto = directory.RequireActive("CTO");
        var sre = directory.RequireActive("SRE");
        Guid? assignmentId = null;
        var employeeId = cto.Id;
        var agentKey = cto.AgentKey;

        if (scenario is "mismatched-employee" or "mismatched-agent-key" or
            "completed-assignment" or "unknown-assignment")
        {
            var assignment = CreateSreAssignment(sre);
            store.RecordPlan(executionId, [assignment]);
            assignmentId = assignment.AssignmentId;
            employeeId = sre.Id;
            agentKey = sre.AgentKey;

            if (scenario == "mismatched-employee")
            {
                employeeId = "different-employee";
                store.StartAssignment(executionId, assignment.AssignmentId);
            }
            else if (scenario == "mismatched-agent-key")
            {
                var engineer = directory.RequireActive("SoftwareEngineer");
                employeeId = sre.Id;
                agentKey = engineer.AgentKey;
                store.StartAssignment(executionId, assignment.AssignmentId);
            }
            else if (scenario == "completed-assignment")
            {
                store.StartAssignment(executionId, assignment.AssignmentId);
                store.FinishAssignment(
                    executionId,
                    assignment.AssignmentId,
                    WorkAssignmentStatus.Completed);
            }
            else
            {
                assignmentId = Guid.NewGuid();
            }
        }
        else if (scenario == "unassigned-non-cto")
        {
            employeeId = sre.Id;
            agentKey = sre.AgentKey;
        }
        else if (scenario == "unassigned-after-plan")
        {
            store.RecordPlan(executionId, [CreateSreAssignment(sre)]);
        }

        var snapshot = Snapshot(
            Organization,
            employeeId,
            agentKey,
            executionId,
            assignmentId,
            origin);
        await AssertRejected(store, snapshot);
    }

    private static async Task AssertRejected(
        InMemoryExecutionLifecycleStore store,
        EmployeeExecutionSnapshot snapshot)
    {
        using var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(
                SyntheticOllamaResponses.Completion()));
        var admission = new OllamaExecutionAdmission(
            new FixedEmployeeExecutionContext(snapshot),
            store);
        using var client = new OllamaChatClient(
            admission.Authorize,
            new OllamaExecutionQuota(),
            terminal);

        await Assert.ThrowsAnyAsync<Exception>(() => client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic unauthorized request")],
            cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(0, terminal.SendCount);
    }

    private static async Task AssertAdmitted(
        InMemoryExecutionLifecycleStore store,
        EmployeeExecutionSnapshot snapshot)
    {
        using var terminal = new SyntheticOllamaTerminalHandler(
            (_, _) => Task.FromResult(
                SyntheticOllamaResponses.Completion()));
        var admission = new OllamaExecutionAdmission(
            new FixedEmployeeExecutionContext(snapshot),
            store);
        using var client = new OllamaChatClient(
            admission.Authorize,
            new OllamaExecutionQuota(),
            terminal);

        await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Synthetic authorized request")],
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(1, terminal.SendCount);
    }

    private static InMemoryExecutionLifecycleStore StartStore(
        Guid executionId,
        AdvisoryExecutionPurpose purpose,
        string organizationId,
        AdvisoryExecutionOrigin origin)
    {
        var store = new InMemoryExecutionLifecycleStore(TimeProvider.System);
        store.Start(
            executionId,
            purpose,
            new WorkItemSeed(organizationId, "Synthetic work item"),
            origin);
        return store;
    }

    private static WorkAssignment CreateSreAssignment(Employee employee) =>
        CreateAssignment(employee, 1);

    private static WorkAssignment CreateAssignment(Employee employee, int sequence) =>
        new(
            Guid.NewGuid(),
            sequence,
            "synthetic-employee-cto",
            employee.Id,
            employee.AgentKey,
            "Investigate synthetic issue",
            "Collect synthetic evidence",
            ImmutableArray.Create("Record a finding"),
            ImmutableArray<string>.Empty,
            WorkAssignmentStatus.Planned);

    private static EmployeeExecutionSnapshot Snapshot(
        string organizationId,
        string employeeId,
        string agentKey,
        Guid? executionId,
        Guid? assignmentId,
        AdvisoryExecutionOrigin? origin) =>
        new(
            organizationId,
            employeeId,
            agentKey,
            new ExecutionScopeSnapshot(
                new UsageExecutionContextSnapshot(executionId, assignmentId),
                origin));

    private sealed class FixedEmployeeExecutionContext(
        EmployeeExecutionSnapshot snapshot) : IEmployeeExecutionContext
    {
        public EmployeeExecutionSnapshot Capture() => snapshot;
    }
}
