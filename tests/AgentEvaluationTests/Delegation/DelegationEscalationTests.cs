using AgentEvaluationTests.Infrastructure;
using Organization.Application.Interfaces.Delegation;
using Organization.Application.Runtime;
using Organization.Contracts.Models.Delegation;
using Organization.Domain.Employees;
using Organization.Domain.Executions;
using Organization.Domain.WorkItems;

namespace AgentEvaluationTests.Delegation;

public sealed class DelegationEscalationTests
{
    [Theory]
    [InlineData(true, EscalationReason.EmployeeRequested)]
    [InlineData(false, EscalationReason.EmployeeRequestDenied)]
    public async Task EscalationStopsLaterAssignments(bool canRequestEscalation, EscalationReason expectedReason)
    {
        var original = new SyntheticEmployeeDirectoryStore().Load();
        var directory = new EmployeeDirectory(original.OrganizationId,
            original.Employees.Select(employee => employee.Role == EmployeeRole.SRE && !canRequestEscalation
                ? new Employee(employee.Id, employee.Role, employee.IsActive,
                    employee.ConfiguredCapabilities.Where(capability => capability != EmployeeCapability.RequestEscalation))
                : employee));
        var sre = directory.RequireActive("SRE");
        var cto = directory.RequireActive("CTO");
        var expectedSreCapabilities = original.RequireActive("SRE").ConfiguredCapabilities
            .Where(capability => canRequestEscalation || capability != EmployeeCapability.RequestEscalation)
            .ToHashSet();
        Assert.NotEmpty(expectedSreCapabilities);
        Assert.True(expectedSreCapabilities.SetEquals(sre.ConfiguredCapabilities));
        var capabilities = directory.Employees.ToDictionary(employee => employee.Id,
            employee => employee.ConfiguredCapabilities.ToHashSet());
        var eligibility = directory.Employees.ToDictionary(employee => employee.Id,
            employee => Enum.GetValues<EmployeeCapability>().ToDictionary(capability => capability,
                capability => EmployeeCapabilityPolicy.IsEligible(directory, directory.OrganizationId,
                    employee.Id, employee.AgentKey, capability)));
        Assert.Equal(canRequestEscalation, EmployeeCapabilityPolicy.IsEligible(directory, directory.OrganizationId,
            sre.Id, sre.AgentKey, EmployeeCapability.RequestEscalation));
        Assert.True(EmployeeReportingPolicy.IsDelegationEligible(directory, directory.OrganizationId,
            cto.Id, cto.AgentKey, sre.Id, sre.AgentKey));

        await using var fixture = new AgentTestFixture(directory);
        var plan = DelegationTestData.CreatePlan(
            DelegationTestData.CreateAssignment(1, "SRE"),
            DelegationTestData.CreateAssignment(2, "SoftwareEngineer"));
        DelegationTestData.RegisterCto(fixture, plan);
        fixture.RegisterTextAgent("SRE", "REQUEST_ESCALATION");
        fixture.RegisterTextAgent("SoftwareEngineer", "Unexpected execution.");
        var service = fixture.Build();

        var result = await service.ExecuteAsync(new DelegationRequest("Investigate incident."),
            TestContext.Current.CancellationToken);

        Assert.Equal("Failed", result.Status);
        var resultAssignment = Assert.Single(result.Results);
        Assert.Equal("Failed", resultAssignment.Status);
        var snapshot = fixture.LifecycleStore.GetWorkItem(result.ExecutionId);
        Assert.NotNull(snapshot);
        Assert.Equal(ExecutionLifecycleStatus.Failed, snapshot.Execution.State.Status);
        Assert.True(snapshot.Execution.State.IsTerminal);
        Assert.False(snapshot.Work.IsAccepted);
        Assert.Equal(new[] { WorkAssignmentStatus.Failed, WorkAssignmentStatus.NotExecuted },
            snapshot.Work.Assignments.Select(assignment => assignment.Status));
        var assigned = snapshot.Work.Assignments[0];
        Assert.Equal(resultAssignment.AssignmentId, assigned.AssignmentId);
        Assert.Equal(sre.Id, assigned.EmployeeId);
        Assert.Equal(sre.AgentKey, assigned.AgentKey);
        Assert.Equal(cto.Id, assigned.AssignedByEmployeeId);
        var escalation = Assert.Single(snapshot.Work.Escalations,
            record => record.TargetKind == ReportingAuthorityKind.Employee);
        Assert.Equal(expectedReason, escalation.Reason);
        Assert.Equal(assigned.AssignmentId, escalation.AssignmentId);
        Assert.Equal(assigned.EmployeeId, escalation.RelatedEmployeeId);
        Assert.Equal(cto.Id, escalation.TargetEmployeeId);
        var ownerReview = Assert.Single(snapshot.Work.Escalations,
            record => record.TargetKind == ReportingAuthorityKind.HumanOwner);
        Assert.Equal(EscalationReason.HumanReviewRequired, ownerReview.Reason);
        Assert.Null(ownerReview.AssignmentId);
        Assert.Null(ownerReview.RelatedEmployeeId);
        Assert.Null(ownerReview.TargetEmployeeId);
        Assert.Equal(2, snapshot.Work.Escalations.Length);
        var failureAudit = Assert.Single(fixture.LifecycleStore.GetAuditTrail(result.ExecutionId),
            entry => entry.Kind == ExecutionAuditKind.AssignmentFinished);
        Assert.Equal(assigned.AssignmentId, failureAudit.ChangedAssignmentId);
        var auditEscalation = Assert.Single(failureAudit.Escalations,
            record => record.TargetKind == ReportingAuthorityKind.Employee);
        Assert.Equal(expectedReason, auditEscalation.Reason);
        Assert.Equal(assigned.AssignmentId, auditEscalation.AssignmentId);
        Assert.Equal(assigned.EmployeeId, auditEscalation.RelatedEmployeeId);
        Assert.Equal(cto.Id, auditEscalation.TargetEmployeeId);
        Assert.Equal(2, fixture.Tracker.Count("CTO"));
        Assert.Equal(1, fixture.Tracker.Count("SRE"));
        Assert.Equal(0, fixture.Tracker.Count("SoftwareEngineer"));
        Assert.Equal(3, fixture.Tracker.TotalCount);
        Assert.All(directory.Employees, employee =>
        {
            Assert.True(capabilities[employee.Id].SetEquals(employee.ConfiguredCapabilities));
            Assert.All(Enum.GetValues<EmployeeCapability>(), capability =>
                Assert.Equal(eligibility[employee.Id][capability], EmployeeCapabilityPolicy.IsEligible(
                    directory, directory.OrganizationId, employee.Id, employee.AgentKey, capability)));
        });
        Assert.Equal(canRequestEscalation, EmployeeCapabilityPolicy.IsEligible(directory, directory.OrganizationId,
            sre.Id, sre.AgentKey, EmployeeCapability.RequestEscalation));
    }

    [Fact]
    public async Task NestedDelegationCannotInvokeAnotherCto()
    {
        await using var fixture = new AgentTestFixture();
        var plan = DelegationTestData.CreatePlan(DelegationTestData.CreateAssignment(1, "SRE"));
        DelegationTestData.RegisterCto(fixture, plan);
        IDelegationService service = null!;
        fixture.RegisterAgent("SRE", async (_, _, cancellationToken) =>
        {
            var execution = Assert.Single(fixture.LifecycleStore.GetAll());
            var before = fixture.LifecycleStore.GetWorkItem(execution.State.ExecutionId);
            Assert.NotNull(before);
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.ExecuteAsync(new DelegationRequest("Nested request."), cancellationToken));
            Assert.Equal("Nested delegation is prohibited.", error.Message);
            Assert.Equal(1, fixture.Tracker.Count("CTO"));
            Assert.Single(fixture.LifecycleStore.GetAll());
            Assert.Equal(before, fixture.LifecycleStore.GetWorkItem(execution.State.ExecutionId));
            return MockChatClientFactory.CreateResponse("Investigation completed.");
        });
        service = fixture.Build();

        var result = await service.ExecuteAsync(new DelegationRequest("Investigate incident."),
            TestContext.Current.CancellationToken);

        Assert.Equal("Completed", result.Status);
        Assert.Equal("Completed", Assert.Single(result.Results).Status);
        Assert.Equal(2, fixture.Tracker.Count("CTO"));
        Assert.Equal(1, fixture.Tracker.Count("SRE"));
        Assert.Equal(3, fixture.Tracker.TotalCount);
        var execution = Assert.Single(fixture.LifecycleStore.GetAll());
        Assert.Equal(result.ExecutionId, execution.State.ExecutionId);
        Assert.Equal(ExecutionLifecycleStatus.Completed, execution.State.Status);
        var snapshot = fixture.LifecycleStore.GetWorkItem(result.ExecutionId);
        Assert.NotNull(snapshot);
        Assert.Equal(WorkAssignmentStatus.Completed, Assert.Single(snapshot.Work.Assignments).Status);
        Assert.Empty(snapshot.Work.Escalations);
    }

    [Fact]
    public async Task OrdinaryTextDoesNotTriggerEscalation()
    {
        const string output = "The phrase REQUEST_ESCALATION is mentioned in this ordinary report.";
        await using var fixture = new AgentTestFixture();
        DelegationTestData.RegisterCto(fixture,
            DelegationTestData.CreatePlan(DelegationTestData.CreateAssignment(1, "SRE")));
        fixture.RegisterTextAgent("SRE", output);
        var service = fixture.Build();

        var result = await service.ExecuteAsync(new DelegationRequest("Investigate incident."),
            TestContext.Current.CancellationToken);

        Assert.Equal("Completed", result.Status);
        var assignment = Assert.Single(result.Results);
        Assert.Equal("Completed", assignment.Status);
        Assert.Equal(output, assignment.Output);
        var snapshot = fixture.LifecycleStore.GetWorkItem(result.ExecutionId);
        Assert.NotNull(snapshot);
        Assert.Equal(ExecutionLifecycleStatus.Completed, snapshot.Execution.State.Status);
        Assert.Equal(WorkAssignmentStatus.Completed, Assert.Single(snapshot.Work.Assignments).Status);
        Assert.Empty(snapshot.Work.Escalations);
    }
}
