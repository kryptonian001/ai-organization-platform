using Organization.Application.Runtime;
using Organization.Contracts.Runtime;
using Organization.Domain.Executions;
using Organization.Domain.WorkItems;
using Organization.Infrastructure.Runtime;

namespace AgentEvaluationTests.Runtime;

public sealed class WorkItemTests
{
    private static WorkAssignment Assignment(int sequence, string role) =>
        new(
            Guid.NewGuid(), sequence, "employee-cto", $"employee-{role}", role,
            "Investigate", "Gather evidence", ["Document findings"], [],
            WorkAssignmentStatus.Planned);

    private static (InMemoryExecutionLifecycleStore Store, Guid ExecutionId) CreateStore()
    {
        var store = new InMemoryExecutionLifecycleStore(TimeProvider.System);
        var executionId = Guid.NewGuid();
        store.Start(executionId, AdvisoryExecutionPurpose.Delegation,
            workItem: new WorkItemSeed("synthetic-organization", "Investigate incident"));
        return (store, executionId);
    }

    [Theory]
    [InlineData(AdvisoryExecutionPurpose.Delegation)]
    [InlineData(AdvisoryExecutionPurpose.IncidentInvestigation)]
    public void NullSeedIsRejectedWithoutAdmission(AdvisoryExecutionPurpose purpose)
    {
        var store = new InMemoryExecutionLifecycleStore(TimeProvider.System);
        var executionId = Guid.NewGuid();

        Assert.Throws<ArgumentNullException>(() => store.Start(executionId, purpose, null!));
        Assert.Null(store.Get(executionId));
        Assert.Null(store.GetWorkItem(executionId));
        Assert.Empty(store.GetHistory(executionId));
        Assert.Empty(store.GetAll());

        store.Start(executionId, purpose, new WorkItemSeed("synthetic-organization", "Investigate incident"));
        var admitted = Assert.IsType<WorkItemSnapshot>(store.GetWorkItem(executionId));
        Assert.Equal(executionId, admitted.Work.Id);
        Assert.Equal(executionId, admitted.Execution.State.ExecutionId);
        Assert.Single(store.GetAll());
    }

    [Fact]
    public void InvalidSeedDoesNotLeaveAnOrphanOrOccupyTheSlot()
    {
        var store = new InMemoryExecutionLifecycleStore(TimeProvider.System);
        var executionId = Guid.NewGuid();

        Assert.Throws<ArgumentException>(() => store.Start(executionId,
            AdvisoryExecutionPurpose.Delegation, new WorkItemSeed("", "Investigate incident")));
        Assert.Null(store.Get(executionId));
        Assert.Null(store.GetWorkItem(executionId));
        Assert.Empty(store.GetHistory(executionId));
        Assert.Empty(store.GetAll());

        store.Start(executionId, AdvisoryExecutionPurpose.Delegation,
            new WorkItemSeed("synthetic-organization", "Investigate incident"));
        Assert.NotNull(store.GetWorkItem(executionId));
        Assert.Single(store.GetAll());
    }

    [Fact]
    public void DuplicateAdmissionCannotReplaceWorkItem()
    {
        var (store, executionId) = CreateStore();
        var original = Assert.IsType<WorkItemSnapshot>(store.GetWorkItem(executionId));
        var replacement = new WorkItemSeed("other-organization", "Different objective");

        Assert.Throws<InvalidOperationException>(() => store.Start(executionId,
            AdvisoryExecutionPurpose.Delegation, replacement));
        Assert.Equal(original, store.GetWorkItem(executionId));
        Assert.Single(store.GetAll());

        store.RecordPlan(executionId, []);
        store.Transition(executionId, ExecutionLifecycleStatus.Completed, ExecutionLifecycleReason.AdvisoryCompleted);
        var completed = Assert.IsType<WorkItemSnapshot>(store.GetWorkItem(executionId));
        Assert.Throws<InvalidOperationException>(() => store.Start(executionId,
            AdvisoryExecutionPurpose.Delegation, replacement));
        Assert.Equal(completed, store.GetWorkItem(executionId));
        Assert.Single(store.GetAll());
    }

    [Fact]
    public void DelegationCannotCompleteWithoutRecordedPlan()
    {
        var (store, executionId) = CreateStore();
        var running = Assert.IsType<WorkItemSnapshot>(store.GetWorkItem(executionId));

        Assert.Throws<InvalidOperationException>(() => store.Transition(executionId,
            ExecutionLifecycleStatus.Completed, ExecutionLifecycleReason.AdvisoryCompleted));
        Assert.Equal(running, store.GetWorkItem(executionId));
        Assert.Single(store.GetHistory(executionId));
    }

    [Fact]
    public void SuccessfulAssignmentRetainsEvidenceIdentity()
    {
        var (store, executionId) = CreateStore();
        var assignment = Assignment(1, "SRE");
        var initial = Assert.IsType<WorkItemSnapshot>(store.GetWorkItem(executionId));
        store.RecordPlan(executionId, [assignment]);
        var planned = Assert.IsType<WorkItemSnapshot>(store.GetWorkItem(executionId));
        store.StartAssignment(executionId, assignment.AssignmentId);
        var running = Assert.IsType<WorkItemSnapshot>(store.GetWorkItem(executionId));
        store.FinishAssignment(executionId, assignment.AssignmentId, WorkAssignmentStatus.Completed);
        store.Transition(executionId, ExecutionLifecycleStatus.Completed, ExecutionLifecycleReason.AdvisoryCompleted);
        var completed = Assert.IsType<WorkItemSnapshot>(store.GetWorkItem(executionId));

        Assert.Equal(executionId, completed.Execution.State.ExecutionId);
        Assert.Equal(executionId, completed.Work.Id);
        Assert.Equal(executionId, completed.Work.ExecutionId);
        Assert.Equal("synthetic-organization", completed.Work.OrganizationId);
        Assert.Equal("Investigate incident", completed.Work.Objective);
        Assert.True(completed.Work.PlanRecorded);
        var stored = Assert.Single(completed.Work.Assignments);
        Assert.Equal(assignment.AssignmentId, stored.AssignmentId);
        Assert.Equal(assignment.EmployeeId, stored.EmployeeId);
        Assert.Equal(assignment.AgentKey, stored.AgentKey);
        Assert.Equal(assignment.AssignedByEmployeeId, stored.AssignedByEmployeeId);
        Assert.Equal(assignment.AcceptanceCriteria, stored.AcceptanceCriteria);
        Assert.Equal(WorkAssignmentStatus.Completed, stored.Status);
        Assert.Equal(assignment with { Status = WorkAssignmentStatus.Completed }, stored);
        Assert.Equal(ExecutionLifecycleStatus.Completed, completed.Execution.State.Status);
        Assert.False(completed.Work.IsAccepted);
        Assert.False(initial.Work.PlanRecorded);
        Assert.Empty(initial.Work.Assignments);
        Assert.Equal(ExecutionLifecycleStatus.Running, initial.Execution.State.Status);
        Assert.Equal(WorkAssignmentStatus.Planned, Assert.Single(planned.Work.Assignments).Status);
        Assert.Equal(WorkAssignmentStatus.Running, Assert.Single(running.Work.Assignments).Status);
        Assert.Equal(ExecutionLifecycleStatus.Running, running.Execution.State.Status);
    }

    [Fact]
    public void CompletedAssignmentCannotCreateFailureEscalation()
    {
        var (store, executionId) = CreateStore();
        var assignment = Assignment(1, "SRE");
        store.RecordPlan(executionId, [assignment]);
        store.StartAssignment(executionId, assignment.AssignmentId);
        var running = Assert.IsType<WorkItemSnapshot>(store.GetWorkItem(executionId));

        Assert.Throws<ArgumentException>(() => store.FinishAssignment(executionId, assignment.AssignmentId,
            WorkAssignmentStatus.Completed, EscalationReason.AssignmentFailed));

        var unchanged = Assert.IsType<WorkItemSnapshot>(store.GetWorkItem(executionId));
        Assert.Equal(running, unchanged);
        Assert.Equal(WorkAssignmentStatus.Running, Assert.Single(unchanged.Work.Assignments).Status);
        Assert.Empty(unchanged.Work.Escalations);
        store.FinishAssignment(executionId, assignment.AssignmentId, WorkAssignmentStatus.Failed);
        var failed = Assert.IsType<WorkItemSnapshot>(store.GetWorkItem(executionId));
        Assert.Equal(WorkAssignmentStatus.Failed, Assert.Single(failed.Work.Assignments).Status);
        Assert.Single(failed.Work.Escalations);
        Assert.Equal(WorkAssignmentStatus.Running, Assert.Single(running.Work.Assignments).Status);
        Assert.Empty(running.Work.Escalations);
        Assert.Equal(running, unchanged);
    }

    [Fact]
    public void FailurePreservesCompletedAndUnexecutedAssignments()
    {
        var (store, executionId) = CreateStore();
        var assignments = new[] { Assignment(1, "SRE"), Assignment(2, "SoftwareEngineer"), Assignment(3, "QAEngineer") };
        store.RecordPlan(executionId, assignments);
        store.StartAssignment(executionId, assignments[0].AssignmentId);
        store.FinishAssignment(executionId, assignments[0].AssignmentId, WorkAssignmentStatus.Completed);
        store.StartAssignment(executionId, assignments[1].AssignmentId);
        store.FinishAssignment(executionId, assignments[1].AssignmentId, WorkAssignmentStatus.Failed);
        store.Transition(executionId, ExecutionLifecycleStatus.Failed, ExecutionLifecycleReason.UnsuccessfulResult);

        var snapshot = Assert.IsType<WorkItemSnapshot>(store.GetWorkItem(executionId));
        Assert.Equal(assignments.Select(a => a.AssignmentId), snapshot.Work.Assignments.Select(a => a.AssignmentId));
        Assert.Equal(new[] { WorkAssignmentStatus.Completed, WorkAssignmentStatus.Failed, WorkAssignmentStatus.NotExecuted },
            snapshot.Work.Assignments.Select(a => a.Status));
        Assert.Equal(ExecutionLifecycleStatus.Failed, snapshot.Execution.State.Status);
    }

    [Fact]
    public void CancellationPreventsAssignmentRestart()
    {
        var (store, executionId) = CreateStore();
        var assignments = new[] { Assignment(1, "SRE"), Assignment(2, "SoftwareEngineer") };
        store.RecordPlan(executionId, assignments);
        Assert.Throws<InvalidOperationException>(() => store.RecordPlan(executionId, assignments));
        store.StartAssignment(executionId, assignments[0].AssignmentId);
        store.Transition(executionId, ExecutionLifecycleStatus.Cancelled, ExecutionLifecycleReason.Cancellation);
        var cancelled = Assert.IsType<WorkItemSnapshot>(store.GetWorkItem(executionId));
        Assert.Equal(new[] { WorkAssignmentStatus.Cancelled, WorkAssignmentStatus.NotExecuted },
            cancelled.Work.Assignments.Select(a => a.Status));
        Assert.Equal(ExecutionLifecycleStatus.Cancelled, cancelled.Execution.State.Status);
        Assert.All(assignments, assignment => Assert.Throws<InvalidOperationException>(
            () => store.StartAssignment(executionId, assignment.AssignmentId)));
        Assert.Throws<InvalidOperationException>(() => store.RecordPlan(executionId, assignments));
        Assert.Equal(cancelled, store.GetWorkItem(executionId));
    }

    [Fact]
    public void AssignmentsCannotExecuteOutOfOrder()
    {
        var (store, executionId) = CreateStore();
        var assignments = new[] { Assignment(1, "SRE"), Assignment(2, "SoftwareEngineer") };
        store.RecordPlan(executionId, assignments);
        var planned = Assert.IsType<WorkItemSnapshot>(store.GetWorkItem(executionId));
        Assert.Throws<InvalidOperationException>(() => store.StartAssignment(executionId, assignments[1].AssignmentId));
        Assert.Equal(planned, store.GetWorkItem(executionId));
        store.StartAssignment(executionId, assignments[0].AssignmentId);
        var running = Assert.IsType<WorkItemSnapshot>(store.GetWorkItem(executionId));
        Assert.Throws<InvalidOperationException>(() => store.StartAssignment(executionId, assignments[1].AssignmentId));
        Assert.Equal(running, store.GetWorkItem(executionId));
        store.FinishAssignment(executionId, assignments[0].AssignmentId, WorkAssignmentStatus.Completed);
        store.StartAssignment(executionId, assignments[1].AssignmentId);
        var ordered = Assert.IsType<WorkItemSnapshot>(store.GetWorkItem(executionId));
        Assert.Equal(new[] { WorkAssignmentStatus.Completed, WorkAssignmentStatus.Running },
            ordered.Work.Assignments.Select(a => a.Status));
    }
}
