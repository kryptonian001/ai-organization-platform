using System.Collections.Immutable;
using Organization.Domain.Executions;
using Organization.Domain.Employees;
using Organization.Domain.Resources;

namespace Organization.Domain.WorkItems;

public sealed record WorkItem
{
    private WorkItem(
        Guid id,
        string organizationId,
        string objective,
        PilotResourceScope? resourceScope)
    {
        Id = id;
        OrganizationId = organizationId;
        Objective = objective;
        ResourceScope = resourceScope;
    }

    public Guid Id { get; }

    // MVP: one execution per work item.
    public Guid ExecutionId => Id;

    public string OrganizationId { get; }

    public string Objective { get; }

    public PilotResourceScope? ResourceScope { get; }

    public bool PlanRecorded { get; private init; }

    public ImmutableArray<WorkAssignment> Assignments
    {
        get;
        private init;
    } = ImmutableArray<WorkAssignment>.Empty;

    public ImmutableArray<EscalationRecord> Escalations
    {
        get;
        private init;
    } = ImmutableArray<EscalationRecord>.Empty;

    // Completion is not acceptance.
    public bool IsAccepted => false;

    public static WorkItem Create(
        Guid id,
        string organizationId,
        string objective,
        PilotResourceScope? resourceScope = null)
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

        if (resourceScope is not null &&
            !StringComparer.Ordinal.Equals(
                resourceScope.OrganizationId,
                organizationId))
        {
            throw new InvalidOperationException(
                "Resource scope organization mismatch.");
        }

        return new WorkItem(
            id,
            organizationId,
            objective,
            resourceScope);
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
        WorkAssignmentStatus outcome,
        EscalationReason? escalationReason = null)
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

        if (outcome == WorkAssignmentStatus.Completed &&
            escalationReason is not null)
        {
            throw new ArgumentException(
                "Completed assignments cannot record failure escalation.");
        }

        var escalations = Escalations;

        if (outcome == WorkAssignmentStatus.Failed)
        {
            var reason = escalationReason ??
                         EscalationReason.AssignmentFailed;

            if (reason is not
                (EscalationReason.AssignmentFailed or
                 EscalationReason.EmployeeRequested or
                 EscalationReason.EmployeeRequestDenied))
            {
                throw new ArgumentException(
                    "Invalid assignment escalation reason.");
            }

            escalations = escalations.Add(
                new EscalationRecord(
                    AssignmentId: assignment.AssignmentId,
                    RelatedEmployeeId: assignment.EmployeeId,
                    TargetKind: ReportingAuthorityKind.Employee,
                    TargetEmployeeId: assignment.AssignedByEmployeeId,
                    Reason: reason));
        }

        return this with
        {
            Assignments = Assignments.SetItem(
                index,
                assignment with
                {
                    Status = outcome
                }),

            Escalations = escalations
        };
    }

    public WorkItem RecordOwnerReview()
    {
        if (Escalations.Any(escalation =>
                escalation.TargetKind ==
                    ReportingAuthorityKind.HumanOwner))
        {
            return this;
        }

        return this with
        {
            Escalations = Escalations.Add(
                new EscalationRecord(
                    AssignmentId: null,
                    RelatedEmployeeId: null,
                    TargetKind: ReportingAuthorityKind.HumanOwner,
                    TargetEmployeeId: null,
                    Reason: EscalationReason.HumanReviewRequired))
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

        var work = this;

        if (executionStatus ==
            ExecutionLifecycleStatus.Failed)
        {
            var running = Assignments.SingleOrDefault(
                assignment => assignment.Status ==
                    WorkAssignmentStatus.Running);

            if (running is not null)
            {
                work = FinishAssignment(
                    running.AssignmentId,
                    WorkAssignmentStatus.Failed);
            }
        }

        return work with
        {
            Assignments = work.Assignments.Select(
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
                            Status =
                                WorkAssignmentStatus.Cancelled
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