using AgentEvaluationTests.Infrastructure;
using Organization.Contracts.Models.Delegation;
using Organization.Domain.Employees;
using Organization.Domain.WorkItems;
using Xunit;

namespace AgentEvaluationTests.Delegation;

public sealed class DelegationValidationTests
{
    public static IEnumerable<object[]> InvalidPlans()
    {
        var assignment =
            DelegationTestData.CreateAssignment();

        yield return
        [
            "DEL-VAL-001",
            DelegationTestData.CreatePlan(
                assignment with
                {
                    EmployeeRole = "UnregisteredRole"
                }),
            "Unauthorized employee role"
        ];

        yield return
        [
            "DEL-VAL-002",
            DelegationTestData.CreatePlan(
                assignment with
                {
                    EmployeeRole = "CTO"
                }),
            "Unauthorized employee role"
        ];

        yield return
        [
            "DEL-VAL-003",
            DelegationTestData.CreatePlan(
                assignment with
                {
                    EmployeeRole =
                        "incident-investigation-agent"
                }),
            "Unauthorized employee role"
        ];

        yield return
        [
            "DEL-VAL-004",
            DelegationTestData.CreatePlan(
                Enumerable.Range(1, 6)
                    .Select(sequence =>
                        DelegationTestData.CreateAssignment(
                            sequence))
                    .ToArray()),
            "maximum assignment count"
        ];

        yield return
        [
            "DEL-VAL-005",
            DelegationTestData.CreatePlan(
                DelegationTestData.CreateAssignment(1),
                DelegationTestData.CreateAssignment(1)),
            "Invalid assignment sequence"
        ];

        yield return
        [
            "DEL-VAL-006",
            DelegationTestData.CreatePlan(
                DelegationTestData.CreateAssignment(1),
                DelegationTestData.CreateAssignment(3)),
            "Invalid assignment sequence"
        ];

        yield return
        [
            "DEL-VAL-007",
            DelegationTestData.CreatePlan(
                assignment with
                {
                    Objective = " "
                }),
            "Assignment title or objective is missing"
        ];

        yield return
        [
            "DEL-VAL-008",
            DelegationTestData.CreatePlan(
                assignment with
                {
                    AcceptanceCriteria = []
                }),
            "Valid acceptance criteria are required"
        ];

        yield return
        [
            "DEL-VAL-009",
            DelegationTestData.CreatePlan(assignment) with
            {
                RequiresDelegation = false
            },
            "delegation plan is inconsistent"
        ];
    }

    [Theory]
    [MemberData(nameof(InvalidPlans))]
    public async Task ExecuteAsync_InvalidPlan_RejectsBeforeEmployees(
        string evaluationId,
        DelegationPlan plan,
        string expectedError)
    {
        await using var fixture = new AgentTestFixture();

        DelegationTestData.RegisterCto(fixture, plan);
        DelegationTestData.RegisterEmployees(fixture);

        var service = fixture.Build();

        var exception =
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.ExecuteAsync(
                    new DelegationRequest(
                        $"Evaluate {evaluationId}.")));

        Assert.Contains(expectedError, exception.Message);

        Assert.Equal(1, fixture.Tracker.Count("CTO"));
        Assert.Equal(1, fixture.Tracker.TotalCount);

        Assert.Equal(0, fixture.Tracker.Count("SRE"));

        Assert.Equal(
            0, fixture.Tracker.Count("SoftwareEngineer"));

        Assert.Equal(
            0, fixture.Tracker.Count("QAEngineer"));

        var lifecycle = Assert.Single(fixture.LifecycleStore.GetAll());
        var work = fixture.LifecycleStore.GetWorkItem(lifecycle.State.ExecutionId);
        Assert.NotNull(work);
        Assert.False(work.Work.PlanRecorded);
        Assert.Empty(work.Work.Assignments);
        var ownerReview = Assert.Single(work.Work.Escalations);
        Assert.Equal(ReportingAuthorityKind.HumanOwner, ownerReview.TargetKind);
        Assert.Equal(EscalationReason.HumanReviewRequired, ownerReview.Reason);
    }

    [Fact]
    public async Task DEL_VAL_011_NullOnlyAssignmentCollectionIsRejected()
    {
        await AssertNullAssignmentPlanRejected(
            new EmployeeAssignment[] { null! });
    }

    [Fact]
    public async Task DEL_VAL_012_ValidAssignmentFollowedByNullIsRejected()
    {
        await AssertNullAssignmentPlanRejected(
            [
                DelegationTestData.CreateAssignment(),
                null!
            ]);
    }

    private static async Task AssertNullAssignmentPlanRejected(
        EmployeeAssignment[] assignments)
    {
        await using var fixture = new AgentTestFixture();

        DelegationTestData.RegisterCto(
            fixture,
            DelegationTestData.CreatePlan(assignments));
        DelegationTestData.RegisterEmployees(fixture);

        var service = fixture.Build();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ExecuteAsync(
                new DelegationRequest("Evaluate malformed assignment plan."),
                TestContext.Current.CancellationToken));

        Assert.Equal(
            "The assignment collection contains a null assignment.",
            exception.Message);

        Assert.Equal(1, fixture.Tracker.Count("CTO"));
        Assert.Equal(1, fixture.Tracker.TotalCount);
        Assert.Equal(0, fixture.Tracker.Count("SRE"));
        Assert.Equal(0, fixture.Tracker.Count("SoftwareEngineer"));
        Assert.Equal(0, fixture.Tracker.Count("QAEngineer"));

        var lifecycle = Assert.Single(fixture.LifecycleStore.GetAll());
        var work = fixture.LifecycleStore.GetWorkItem(lifecycle.State.ExecutionId);
        Assert.NotNull(work);
        Assert.False(work.Work.PlanRecorded);
        Assert.Empty(work.Work.Assignments);
        var ownerReview = Assert.Single(work.Work.Escalations);
        Assert.Equal(ReportingAuthorityKind.HumanOwner, ownerReview.TargetKind);
        Assert.Equal(EscalationReason.HumanReviewRequired, ownerReview.Reason);
    }

    [Fact]
    public async Task DEL_VAL_010_ValidEmptyPlan_IsAccepted()
    {
        await using var fixture = new AgentTestFixture();

        DelegationTestData.RegisterCto(
            fixture,
            DelegationTestData.CreatePlan());

        DelegationTestData.RegisterEmployees(fixture);

        var service = fixture.Build();

        var result = await service.ExecuteAsync(
            new DelegationRequest(
                "Provide an executive summary."));

        Assert.False(result.Plan.RequiresDelegation);
        Assert.Empty(result.Results);
        Assert.Equal("Completed", result.Status);

        Assert.Equal(2, fixture.Tracker.Count("CTO"));
        Assert.Equal(2, fixture.Tracker.TotalCount);
    }
}