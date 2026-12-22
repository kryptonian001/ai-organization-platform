using AgentEvaluationTests.Infrastructure;
using Organization.Contracts.Models.Delegation;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.WorkItems;

namespace AgentEvaluationTests.Delegation;

public sealed class DelegationExecutionTests
{
    [Fact]
    public async Task ExecuteAsync_ValidPlan_CompletesAssignments()
    {
        // Arrange
        await using var fixture = new AgentTestFixture();

        var plan = DelegationTestData.CreatePlan(
            DelegationTestData.CreateAssignment(1, "SRE"),
            DelegationTestData.CreateAssignment(
                2, "SoftwareEngineer"),
            DelegationTestData.CreateAssignment(
                3, "QAEngineer"));

        DelegationTestData.RegisterCto(fixture, plan);
        DelegationTestData.RegisterEmployees(fixture);

        var service = fixture.Build();

        // Act
        var result = await service.ExecuteAsync(
            new DelegationRequest(
                "Investigate website failure."));

        // Assert
        Assert.Equal("Completed", result.Status);

        var lifecycle = fixture.LifecycleStore.Get(result.ExecutionId);

        Assert.NotNull(lifecycle);

        Assert.Equal(
            result.ExecutionId,
            lifecycle.State.ExecutionId);

        Assert.Equal(
            ExecutionLifecycleStatus.Completed,
            lifecycle.State.Status);

        Assert.Equal(
            ExecutionLifecycleReason.AdvisoryCompleted,
            lifecycle.State.Reason);

        Assert.True(lifecycle.State.IsTerminal);

        Assert.NotNull(lifecycle.State.CompletedAtUtc);


        Assert.Equal(3, result.Results.Length);

        Assert.All(
            result.Results,
            assignment => Assert.Equal(
                "Completed", assignment.Status));

        var work = fixture.LifecycleStore.GetWorkItem(result.ExecutionId);
        Assert.NotNull(work);
        Assert.True(work.Work.PlanRecorded);
        Assert.False(work.Work.IsAccepted);
        Assert.Equal(result.Results.Select(a => a.AssignmentId),
            work.Work.Assignments.Select(a => a.AssignmentId));
        Assert.Equal(result.Results.Select(a => a.EmployeeRole),
            work.Work.Assignments.Select(a => a.AgentKey));
        Assert.Equal(new[] { "synthetic-employee-sre", "synthetic-employee-software", "synthetic-employee-qa" },
            work.Work.Assignments.Select(a => a.EmployeeId));
        Assert.All(work.Work.Assignments,
            assignment => Assert.Equal(WorkAssignmentStatus.Completed, assignment.Status));
        Assert.Empty(work.Work.Escalations);

        Assert.Equal(2, fixture.Tracker.Count("CTO"));
        Assert.Equal(1, fixture.Tracker.Count("SRE"));
        Assert.Equal(
            1, fixture.Tracker.Count("SoftwareEngineer"));
        Assert.Equal(
            1, fixture.Tracker.Count("QAEngineer"));

        Assert.Equal(5, fixture.Tracker.TotalCount);

        Assert.Equal(
            "Executive assessment completed.",
            result.ExecutiveAssessment);
    }

    [Fact]
    public async Task ExecuteAsync_ValidPlan_PreservesOrder()
    {
        await using var fixture = new AgentTestFixture();

        var plan = DelegationTestData.CreatePlan(
            DelegationTestData.CreateAssignment(1, "SRE"),
            DelegationTestData.CreateAssignment(
                2, "SoftwareEngineer"),
            DelegationTestData.CreateAssignment(
                3, "QAEngineer"));

        DelegationTestData.RegisterCto(fixture, plan);
        DelegationTestData.RegisterEmployees(fixture);

        var service = fixture.Build();

        await service.ExecuteAsync(
            new DelegationRequest("Investigate incident."));

        var actualOrder = fixture.Tracker
            .GetInvocations()
            .Select(invocation => invocation.EmployeeRole)
            .ToArray();

        Assert.Equal(
            new[]
            {
                "CTO",
                "SRE",
                "SoftwareEngineer",
                "QAEngineer",
                "CTO"
            },
            actualOrder);
    }

    [Fact]
    public async Task ExecuteAsync_PassesPreviousEmployeeResults()
    {
        await using var fixture = new AgentTestFixture();

        const string evidenceMarker = "SRE-EVIDENCE-729";

        var plan = DelegationTestData.CreatePlan(
            DelegationTestData.CreateAssignment(1, "SRE"),
            DelegationTestData.CreateAssignment(
                2, "SoftwareEngineer"));

        DelegationTestData.RegisterCto(fixture, plan);

        fixture.RegisterTextAgent("SRE", evidenceMarker);

        fixture.RegisterTextAgent(
            "SoftwareEngineer",
            "Remediation proposal completed.");

        var service = fixture.Build();

        await service.ExecuteAsync(
            new DelegationRequest("Investigate incident."));

        var engineerInvocation = Assert.Single(
            fixture.Tracker.GetInvocations(
                "SoftwareEngineer"));

        Assert.Contains(
            engineerInvocation.Messages,
            message => message.Contains(evidenceMarker));

        var finalCtoInvocation = fixture.Tracker
            .GetInvocations("CTO")
            .Last();

        Assert.Contains(
            finalCtoInvocation.Messages,
            message => message.Contains(evidenceMarker));
    }

    [Fact]
    public async Task ExecuteAsync_NoDelegation_InvokesOnlyCto()
    {
        await using var fixture = new AgentTestFixture();

        var plan = DelegationTestData.CreatePlan();

        DelegationTestData.RegisterCto(fixture, plan);
        DelegationTestData.RegisterEmployees(fixture);

        var service = fixture.Build();

        var result = await service.ExecuteAsync(
            new DelegationRequest(
                "Explain your responsibilities."));

        Assert.False(result.Plan.RequiresDelegation);
        Assert.Empty(result.Results);
        Assert.Equal("Completed", result.Status);

        var lifecycle = fixture.LifecycleStore.Get(result.ExecutionId);

        Assert.NotNull(lifecycle);

        Assert.Equal(
            result.ExecutionId,
            lifecycle.State.ExecutionId);

        Assert.Equal(
            ExecutionLifecycleStatus.Completed,
            lifecycle.State.Status);

        Assert.Equal(
            ExecutionLifecycleReason.AdvisoryCompleted,
            lifecycle.State.Reason);

        Assert.True(lifecycle.State.IsTerminal);

        Assert.NotNull(lifecycle.State.CompletedAtUtc);

        var work = fixture.LifecycleStore.GetWorkItem(result.ExecutionId);
        Assert.NotNull(work);
        Assert.True(work.Work.PlanRecorded);
        Assert.Empty(work.Work.Assignments);
        Assert.False(work.Work.IsAccepted);

        Assert.Equal(2, fixture.Tracker.Count("CTO"));
        Assert.Equal(2, fixture.Tracker.TotalCount);
    }

    [Fact]
    public async Task IneligibleEmployeePreventsPlanAdmission()
    {
        var original = new SyntheticEmployeeDirectoryStore().Load();
        var directory = new EmployeeDirectory(original.OrganizationId,
            original.Employees.Select(employee => employee.Role == EmployeeRole.SRE
                ? new Employee(employee.Id, employee.Role, true, [])
                : employee));
        await using var fixture = new AgentTestFixture(directory);
        var plan = DelegationTestData.CreatePlan(
            DelegationTestData.CreateAssignment(1, "SoftwareEngineer"),
            DelegationTestData.CreateAssignment(2, "SRE"));
        DelegationTestData.RegisterCto(fixture, plan);
        DelegationTestData.RegisterEmployees(fixture);
        var service = fixture.Build();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ExecuteAsync(new DelegationRequest("Investigate incident."),
                TestContext.Current.CancellationToken));

        Assert.Equal("Employee delegation is not eligible.", error.Message);
        Assert.Equal(1, fixture.Tracker.Count("CTO"));
        Assert.Equal(1, fixture.Tracker.TotalCount);
        Assert.Equal(0, fixture.Tracker.Count("SRE"));
        Assert.Equal(0, fixture.Tracker.Count("SoftwareEngineer"));
        Assert.Equal(0, fixture.Tracker.Count("QAEngineer"));
        var lifecycle = Assert.Single(fixture.LifecycleStore.GetAll());
        Assert.Equal(ExecutionLifecycleStatus.Failed, lifecycle.State.Status);
        Assert.Equal(ExecutionLifecycleReason.ExecutionException, lifecycle.State.Reason);
        var work = fixture.LifecycleStore.GetWorkItem(lifecycle.State.ExecutionId);
        Assert.NotNull(work);
        Assert.False(work.Work.PlanRecorded);
        Assert.Empty(work.Work.Assignments);
    }
}