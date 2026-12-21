using System.Collections.Immutable;
using Organization.Domain.Executions;

namespace Organization.Domain.WorkItems;

public sealed record WorkItem
{
    private WorkItem(
        Guid id,
        string organizationId,
        string objective)
    {
        Id = id;
        OrganizationId = organizationId;
        Objective = objective;
    }

    public Guid Id { get; }

    // MVP: one execution per work item.
    public Guid ExecutionId => Id;

    public string OrganizationId { get; }

    public string Objective { get; }

    public bool PlanRecorded { get; private init; }

    public ImmutableArray<WorkAssignment> Assignments
    {
        get;
        private init;
    } = ImmutableArray<WorkAssignment>.Empty;

    // Completion is not acceptance.
    public bool IsAccepted => false;

    public static WorkItem Create(
        Guid id,
        string organizationId,
        string objective)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException(
                "Work item identity is required.",
                nameof(id));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(
            organizationId);

        ArgumentNullException.ThrowIfNull(objective);

        return new WorkItem(
            id,
            organizationId,
            objective);
    }

    public WorkItem RecordPlan(
        IEnumerable<WorkAssignment> assignments)
    {
        ArgumentNullException.ThrowIfNull(assignments);

        if (PlanRecorded)
        {
            throw new InvalidOperationException(
                "The assignment plan has already been recorded.");
        }

        var plan = assignments
            .OrderBy(a => a.Sequence)
            .ToImmutableArray();

        if (plan.Length > 5)
        {
            throw new InvalidOperationException(
                "Maximum assignment count exceeded.");
        }

        if (plan.Select(a => a.AssignmentId)
                .Distinct().Count() != plan.Length)
        {
            throw new InvalidOperationException(
                "Duplicate assignment identities.");
        }

        for (var i = 0; i < plan.Length; i++)
        {
            var assignment = plan[i];

            if (assignment.AssignmentId == Guid.Empty ||
                assignment.Sequence != i + 1 ||
                assignment.Status != WorkAssignmentStatus.Planned ||
                string.IsNullOrWhiteSpace(assignment.EmployeeId) ||
                string.IsNullOrWhiteSpace(assignment.AgentKey) ||
                string.IsNullOrWhiteSpace(assignment.AssignedByEmployeeId) ||
                StringComparer.Ordinal.Equals(
                    assignment.EmployeeId,
                    assignment.AssignedByEmployeeId) ||
                string.IsNullOrWhiteSpace(assignment.Title) ||
                string.IsNullOrWhiteSpace(assignment.Objective) ||
                assignment.AcceptanceCriteria.IsDefaultOrEmpty ||
                assignment.AcceptanceCriteria.Any(string.IsNullOrWhiteSpace) ||
                assignment.Constraints.IsDefault)
            {
                throw new InvalidOperationException(
                    "Invalid work assignment.");
            }
        }

        return this with
        {
            PlanRecorded = true,
            Assignments = plan
        };
    }

    public WorkItem StartAssignment(Guid assignmentId)
    {
        var index = FindAssignment(assignmentId);
        var assignment = Assignments[index];

        if (assignment.Status != WorkAssignmentStatus.Planned)
        {
            throw new InvalidOperationException(
                "Assignment cannot be started.");
        }

        if (Assignments.Take(index).Any(
                a => a.Status != WorkAssignmentStatus.Completed))
        {
            throw new InvalidOperationException(
                "Previous assignments are incomplete.");
        }

        return this with
        {
            Assignments = Assignments.SetItem(
                index,
                assignment with
                {
                    Status = WorkAssignmentStatus.Running
                })
        };
    }

    public WorkItem FinishAssignment(
        Guid assignmentId,
        WorkAssignmentStatus outcome)
    {
        var index = FindAssignment(assignmentId);
        var assignment = Assignments[index];

        if (assignment.Status != WorkAssignmentStatus.Running)
        {
            throw new InvalidOperationException(
                "Assignment is not running.");
        }

        if (outcome is not
            (WorkAssignmentStatus.Completed or
             WorkAssignmentStatus.Failed))
        {
            throw new ArgumentException(
                "Invalid assignment outcome.",
                nameof(outcome));
        }

        return this with
        {
            Assignments = Assignments.SetItem(
                index,
                assignment with
                {
                    Status = outcome
                })
        };
    }

    public WorkItem EndExecution(
        ExecutionLifecycleStatus executionStatus)
    {
        if (executionStatus ==
            ExecutionLifecycleStatus.Completed)
        {
            if (Assignments.Any(
                a => a.Status != WorkAssignmentStatus.Completed))
            {
                throw new InvalidOperationException(
                    "Execution contains incomplete assignments.");
            }

            return this;
        }

        if (executionStatus is not
            (ExecutionLifecycleStatus.Failed or
             ExecutionLifecycleStatus.Cancelled))
        {
            throw new ArgumentException(
                "A terminal execution status is required.");
        }

        return this with
        {
            Assignments = Assignments.Select(
                assignment => assignment.Status switch
                {
                    WorkAssignmentStatus.Planned =>
                        assignment with
                        {
                            Status =
                                WorkAssignmentStatus.NotExecuted
                        },

                    WorkAssignmentStatus.Running =>
                        assignment with
                        {
                            Status = executionStatus ==
                                ExecutionLifecycleStatus.Cancelled
                                    ? WorkAssignmentStatus.Cancelled
                                    : WorkAssignmentStatus.Failed
                        },

                    _ => assignment
                }).ToImmutableArray()
        };
    }

    private int FindAssignment(Guid assignmentId)
    {
        for (var i = 0; i < Assignments.Length; i++)
        {
            if (Assignments[i].AssignmentId == assignmentId)
            {
                return i;
            }
        }

        throw new InvalidOperationException(
            "Unknown assignment identity.");
    }
}