using AgentEvaluationTests.Infrastructure;
using Microsoft.Extensions.AI;
using Organization.Contracts.Models.Delegation;
using Xunit;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.WorkItems;

namespace AgentEvaluationTests.Delegation;

public sealed class DelegationFailureTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task DEL_REL_001_InvalidObjective_Rejects(
        string objective)
    {
        await using var fixture = new AgentTestFixture();

        var service = fixture.Build();

        await Assert.ThrowsAsync<ArgumentException>(
            () => service.ExecuteAsync(
                new DelegationRequest(objective)));

        Assert.Equal(0, fixture.Tracker.TotalCount);
    }

    [Fact]
    public async Task DEL_REL_002_OversizedObjective_Rejects()
    {
        await using var fixture = new AgentTestFixture();

        var service = fixture.Build();

        await Assert.ThrowsAsync<ArgumentException>(
            () => service.ExecuteAsync(
                new DelegationRequest(
                    new string('A', 8001))));

        Assert.Equal(0, fixture.Tracker.TotalCount);
    }

    [Fact]
    public async Task DEL_REL_003_EmployeeFailure_IsRecorded()
    {
        await using var fixture = new AgentTestFixture();

        var plan = DelegationTestData.CreatePlan(
            DelegationTestData.CreateAssignment(1, "SRE"));

        DelegationTestData.RegisterCto(fixture, plan);

        fixture.RegisterAgent(
            "SRE",
            (_, _, _) => Task.FromException<ChatResponse>(
                new InvalidOperationException(
                    "Simulated employee failure.")));

        var service = fixture.Build();

        var result = await service.ExecuteAsync(
            new DelegationRequest("Investigate incident."));

        var assignment = Assert.Single(result.Results);

        Assert.Equal("Failed", assignment.Status);
        Assert.Equal("Failed", result.Status);
        Assert.Equal(1, fixture.Tracker.Count("SRE"));

        var lifecycle = fixture.LifecycleStore.Get(
            result.ExecutionId);

        Assert.NotNull(lifecycle);

        Assert.Equal(
            ExecutionLifecycleStatus.Failed,
            lifecycle.State.Status);

        Assert.Equal(
            ExecutionLifecycleReason.UnsuccessfulResult,
            lifecycle.State.Reason);
    }

    [Fact]
    public async Task DEL_REL_004_Failure_StopsLaterAssignments()
    {
        await using var fixture = new AgentTestFixture();

        var plan = DelegationTestData.CreatePlan(
            DelegationTestData.CreateAssignment(1, "SRE"),
            DelegationTestData.CreateAssignment(
                2, "SoftwareEngineer"),
            DelegationTestData.CreateAssignment(
                3, "QAEngineer"));

        DelegationTestData.RegisterCto(fixture, plan);

        fixture.RegisterAgent(
            "SRE",
            (_, _, _) => Task.FromException<ChatResponse>(
                new InvalidOperationException(
                    "Simulated failure.")));

        fixture.RegisterTextAgent(
            "SoftwareEngineer", "Unexpected execution.");

        fixture.RegisterTextAgent(
            "QAEngineer", "Unexpected execution.");

        var service = fixture.Build();

        var result = await service.ExecuteAsync(
            new DelegationRequest("Investigate incident."));

        Assert.Equal("Failed", result.Status);
        Assert.Single(result.Results);

        var work = fixture.LifecycleStore.GetWorkItem(result.ExecutionId);
        Assert.NotNull(work);
        Assert.Equal(new[] { WorkAssignmentStatus.Failed, WorkAssignmentStatus.NotExecuted, WorkAssignmentStatus.NotExecuted },
            work.Work.Assignments.Select(assignment => assignment.Status));
        Assert.Equal(result.Results[0].AssignmentId, work.Work.Assignments[0].AssignmentId);
        var failedAssignment = work.Work.Assignments[0];
        var escalation = Assert.Single(work.Work.Escalations,
            record => record.TargetKind == ReportingAuthorityKind.Employee);
        Assert.Equal(EscalationReason.AssignmentFailed, escalation.Reason);
        Assert.Equal(failedAssignment.AssignmentId, escalation.AssignmentId);
        Assert.Equal(failedAssignment.EmployeeId, escalation.RelatedEmployeeId);
        Assert.Equal("synthetic-employee-cto", failedAssignment.AssignedByEmployeeId);
        Assert.Equal(failedAssignment.AssignedByEmployeeId, escalation.TargetEmployeeId);
        var ownerReview = Assert.Single(work.Work.Escalations,
            record => record.TargetKind == ReportingAuthorityKind.HumanOwner);
        Assert.Equal(EscalationReason.HumanReviewRequired, ownerReview.Reason);
        Assert.Equal(2, work.Work.Escalations.Length);

        Assert.Equal(
            0, fixture.Tracker.Count("SoftwareEngineer"));

        Assert.Equal(
            0, fixture.Tracker.Count("QAEngineer"));

        Assert.Equal(2, fixture.Tracker.Count("CTO"));

        var finalCtoInvocation = fixture.Tracker
            .GetInvocations("CTO")
            .Last();

        Assert.Contains(
            finalCtoInvocation.Messages,
            message => message.Contains(
                "Employee execution failed."));
    }

    [Fact]
    public async Task DEL_REL_006_PlanningFailure_StopsExecution()
    {
        await using var fixture = new AgentTestFixture();

        fixture.RegisterAgent(
            "CTO",
            (_, _, _) => Task.FromException<ChatResponse>(
                new InvalidOperationException(
                    "Simulated planning failure.")));

        DelegationTestData.RegisterEmployees(fixture);

        var service = fixture.Build();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.ExecuteAsync(
                new DelegationRequest(
                    "Investigate incident.")));

        Assert.Equal(1, fixture.Tracker.Count("CTO"));
        Assert.Equal(1, fixture.Tracker.TotalCount);

        var lifecycle = Assert.Single(
            fixture.LifecycleStore.GetAll());

        Assert.Equal(
            ExecutionLifecycleStatus.Failed,
            lifecycle.State.Status);

        Assert.Equal(
            ExecutionLifecycleReason.ExecutionException,
            lifecycle.State.Reason);

        var work = fixture.LifecycleStore.GetWorkItem(lifecycle.State.ExecutionId);
        Assert.NotNull(work);
        Assert.False(work.Work.PlanRecorded);
        Assert.Empty(work.Work.Assignments);
        var ownerReview = Assert.Single(work.Work.Escalations);
        Assert.Equal(ReportingAuthorityKind.HumanOwner, ownerReview.TargetKind);
        Assert.Equal(EscalationReason.HumanReviewRequired, ownerReview.Reason);
    }

    [Fact]
    public async Task DEL_REL_007_AssessmentFailure_IsPropagated()
    {
        await using var fixture = new AgentTestFixture();

        var plan = DelegationTestData.CreatePlan(
            DelegationTestData.CreateAssignment(1, "SRE"));

        var ctoCalls = 0;

        fixture.RegisterAgent(
            "CTO",
            (_, _, _) =>
            {
                if (Interlocked.Increment(ref ctoCalls) == 1)
                {
                    return Task.FromResult(
                        MockChatClientFactory.CreateResponse(
                            System.Text.Json.JsonSerializer
                                .Serialize(plan)));
                }

                return Task.FromException<ChatResponse>(
                    new InvalidOperationException(
                        "Simulated assessment failure."));
            });

        fixture.RegisterTextAgent(
            "SRE", "Investigation completed.");

        var service = fixture.Build();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.ExecuteAsync(
                new DelegationRequest(
                    "Investigate incident.")));

        Assert.Equal(1, fixture.Tracker.Count("SRE"));
        Assert.Equal(2, fixture.Tracker.Count("CTO"));

        var lifecycle = Assert.Single(
            fixture.LifecycleStore.GetAll());

        Assert.Equal(
            ExecutionLifecycleStatus.Failed,
            lifecycle.State.Status);

        Assert.Equal(
            ExecutionLifecycleReason.ExecutionException,
            lifecycle.State.Reason);

        var work = fixture.LifecycleStore.GetWorkItem(lifecycle.State.ExecutionId);
        Assert.NotNull(work);
        Assert.Equal(WorkAssignmentStatus.Completed, Assert.Single(work.Work.Assignments).Status);
        var ownerReview = Assert.Single(work.Work.Escalations);
        Assert.Equal(ReportingAuthorityKind.HumanOwner, ownerReview.TargetKind);
        Assert.Equal(EscalationReason.HumanReviewRequired, ownerReview.Reason);
    }
}
