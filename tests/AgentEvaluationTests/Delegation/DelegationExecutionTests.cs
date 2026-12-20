using AgentEvaluationTests.Infrastructure;
using Organization.Contracts.Models.Delegation;
using Organization.Domain.Executions;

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


        Assert.Equal(2, fixture.Tracker.Count("CTO"));
        Assert.Equal(2, fixture.Tracker.TotalCount);
    }
}