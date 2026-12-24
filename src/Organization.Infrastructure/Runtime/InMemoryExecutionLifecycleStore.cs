using Organization.Application.Exceptions;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Runtime;
using Organization.Contracts.Runtime;
using Organization.Domain.Executions;
using Organization.Domain.WorkItems;
using System.Collections.Immutable;

namespace Organization.Infrastructure.Runtime;

public sealed class InMemoryExecutionLifecycleStore(
    TimeProvider timeProvider)
    : IExecutionLifecycleStore
{
    private readonly object _sync = new();

    private readonly Dictionary<Guid,List<ExecutionLifecycleRecord>> _history = [];

    private readonly Dictionary<Guid, WorkItem> _workItems = [];

    private readonly Dictionary<Guid, List<ExecutionAuditEntry>> _auditHistory = [];


    private Guid? _activeExecutionId;

    public ExecutionLifecycleRecord Start(
        Guid executionId,
        AdvisoryExecutionPurpose purpose,
        WorkItemSeed workItem,
        AdvisoryExecutionOrigin? origin = null)
    {
        ArgumentNullException.ThrowIfNull(workItem);

        if (!Enum.IsDefined(purpose))
        {
            throw new ArgumentOutOfRangeException(
                nameof(purpose));
        }

        if (origin is not null)
        {
            if (origin.Purpose != purpose)
            {
                throw new ArgumentException(
                    "Execution origin purpose mismatch.",
                    nameof(origin));
            }

            ArgumentException.ThrowIfNullOrWhiteSpace(
                origin.InitiatingPrincipal);
        }

        lock (_sync)
        {
            if (_history.ContainsKey(executionId))
            {
                throw new InvalidOperationException(
                    "Execution identity already exists.");
            }

            if (_activeExecutionId is not null)
            {
                throw new ExecutionBusyException();
            }

            var state = ExecutionLifecycle.Start(
                executionId,
                timeProvider.GetUtcNow());

            var record = new ExecutionLifecycleRecord(
                state,
                purpose,
                origin?.InitiatingPrincipal);

            var work = WorkItem.Create(
                executionId,
                workItem.OrganizationId,
                workItem.Objective,
                workItem.ResourceScope);

            _workItems.Add(executionId, work);

            _history.Add(
                executionId,
                [record]);

            AppendAudit(ExecutionAuditKind.ExecutionAdmitted,
                record,
                work,
                state.ChangedAtUtc);

            _activeExecutionId = executionId;

            return record;
        }
    }

    public ExecutionLifecycleRecord Transition(
        Guid executionId,
        ExecutionLifecycleStatus next,
        ExecutionLifecycleReason reason)
    {
        lock (_sync)
        {
            if (!_history.TryGetValue(
                    executionId,
                    out var records))
            {
                throw new InvalidOperationException(
                    "Execution identity is unknown.");
            }

            var current = records[^1];

            var nextState = current.State.Transition(
                next,
                reason,
                timeProvider.GetUtcNow());

            if (_activeExecutionId != executionId)
            {
                throw new InvalidOperationException(
                    "Execution does not own the active slot.");
            }

            var updated = current with
            {
                State = nextState
            };

            if (nextState.IsTerminal)
            {
                var work = _workItems[executionId];
                if (next == ExecutionLifecycleStatus.Completed &&
                    current.Purpose == AdvisoryExecutionPurpose.Delegation &&
                    !work.PlanRecorded)
                {
                    throw new InvalidOperationException(
                        "Delegation has no recorded assignment plan.");
                }

                var endedWork = work.EndExecution(next);

                if (next == ExecutionLifecycleStatus.Failed &&
                    current.Purpose == AdvisoryExecutionPurpose.Delegation)
                {
                    endedWork = endedWork.RecordOwnerReview();
                }

                _workItems[executionId] = endedWork;
            }

            records.Add(updated);

            AppendAudit(
                ExecutionAuditKind.LifecycleChanged,
                updated,
                _workItems[executionId],
                updated.State.ChangedAtUtc);

            if (nextState.IsTerminal)
            {
                _activeExecutionId = null;
            }

            return updated;
        }
    }

    public ExecutionLifecycleRecord? Get(
        Guid executionId)
    {
        lock (_sync)
        {
            return _history.TryGetValue(
                executionId,
                out var records)
                    ? records[^1]
                    : null;
        }
    }

    public IReadOnlyList<ExecutionLifecycleRecord> GetAll()
    {
        lock (_sync)
        {
            return _history.Values
                .Select(records => records[^1])
                .ToArray();
        }
    }

    public IReadOnlyList<ExecutionLifecycleRecord> GetHistory(
        Guid executionId)
    {
        lock (_sync)
        {
            return _history.TryGetValue(
                executionId,
                out var records)
                    ? records.ToArray()
                    : Array.Empty<ExecutionLifecycleRecord>();
        }
    }

    public WorkItemSnapshot? GetWorkItem(Guid executionId)
    {
        lock (_sync)
        {
            if (!_workItems.TryGetValue(
                    executionId,
                    out var work))
            {
                return null;
            }

            return new WorkItemSnapshot(
                _history[executionId][^1],
                work);
        }
    }

    public void RecordPlan(
        Guid executionId,
        IEnumerable<WorkAssignment> assignments)
    {
        UpdateWork(
            executionId,
            ExecutionAuditKind.PlanRecorded,
            work => work.RecordPlan(assignments));
    }

    public void StartAssignment(
        Guid executionId,
        Guid assignmentId)
    {
        UpdateWork(
            executionId,
            ExecutionAuditKind.AssignmentStarted,
            work => work.StartAssignment(assignmentId),
            assignmentId);
    }

    public void FinishAssignment(
        Guid executionId,
        Guid assignmentId,
        WorkAssignmentStatus outcome,
        EscalationReason? escalationReason = null)
    {
        UpdateWork(
            executionId,
            ExecutionAuditKind.AssignmentFinished,
            work => work.FinishAssignment(
                assignmentId,
                outcome,
                escalationReason),
            assignmentId);
    }

    private void UpdateWork(
        Guid executionId,
        ExecutionAuditKind kind,
        Func<WorkItem, WorkItem> update,
        Guid? changedAssignmentId = null)
    {
        lock (_sync)
        {
            if (_activeExecutionId != executionId ||
                !_workItems.TryGetValue(
                    executionId,
                    out var work) ||
                !_history.TryGetValue(
                    executionId,
                    out var history))
            {
                throw new InvalidOperationException(
                    "Active work item is required.");
            }

            var execution = history[^1];

            if (execution.State.Status !=
                    ExecutionLifecycleStatus.Running ||
                execution.Purpose !=
                    AdvisoryExecutionPurpose.Delegation)
            {
                throw new InvalidOperationException(
                    "Assignment modifications are prohibited.");
            }

            var updated = update(work);
            var occurredAt = timeProvider.GetUtcNow();

            _workItems[executionId] = updated;

            AppendAudit(
                kind,
                execution,
                updated,
                occurredAt,
                changedAssignmentId);
        }
    }

    public ImmutableArray<ExecutionAuditEntry> GetAuditTrail(
    Guid executionId)
    {
        lock (_sync)
        {
            return _auditHistory.TryGetValue(
                executionId,
                out var entries)
                    ? entries.ToImmutableArray()
                    : ImmutableArray<ExecutionAuditEntry>.Empty;
        }
    }

    private void AppendAudit(
    ExecutionAuditKind kind,
    ExecutionLifecycleRecord execution,
    WorkItem work,
    DateTimeOffset occurredAt,
    Guid? changedAssignmentId = null)
    {
        if (!_auditHistory.TryGetValue(
                work.ExecutionId,
                out var entries))
        {
            entries = [];
            _auditHistory.Add(work.ExecutionId, entries);
        }

        var timestamp = occurredAt.ToUniversalTime();

        if (entries.Count > 0 &&
            timestamp < entries[^1].OccurredAtUtc)
        {
            timestamp = entries[^1].OccurredAtUtc;
        }

        var assignments = work.Assignments
            .Select(assignment =>
                new AssignmentAuditReference(
                    assignment.AssignmentId,
                    assignment.Sequence,
                    assignment.AssignedByEmployeeId,
                    assignment.EmployeeId,
                    assignment.Status))
            .ToImmutableArray();

        entries.Add(
            new ExecutionAuditEntry(
                Sequence: (long)entries.Count + 1,
                OccurredAtUtc: timestamp,
                Kind: kind,
                ExecutionId: work.ExecutionId,
                WorkItemId: work.Id,
                OrganizationId: work.OrganizationId,
                Purpose: execution.Purpose,
                InitiatingPrincipal:
                    execution.InitiatingPrincipal,
                LifecycleStatus:
                    execution.State.Status,
                LifecycleReason:
                    execution.State.Reason,
                ChangedAssignmentId:
                    changedAssignmentId,
                PlanRecorded: work.PlanRecorded,
                IsAccepted: work.IsAccepted,
                Assignments: assignments,
                Escalations: work.Escalations));
    }
}