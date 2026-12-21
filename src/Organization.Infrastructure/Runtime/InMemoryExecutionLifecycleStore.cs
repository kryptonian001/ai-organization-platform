using Organization.Application.Exceptions;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Runtime;
using Organization.Contracts.Runtime;
using Organization.Domain.Executions;
using Organization.Domain.WorkItems;

namespace Organization.Infrastructure.Runtime;

public sealed class InMemoryExecutionLifecycleStore(
    TimeProvider timeProvider)
    : IExecutionLifecycleStore
{
    private readonly object _sync = new();

    private readonly Dictionary<Guid,List<ExecutionLifecycleRecord>> _history = [];

    private readonly Dictionary<Guid, WorkItem> _workItems = [];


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
                workItem.Objective);

            _workItems.Add(executionId, work);

            _history.Add(
                executionId,
                [record]);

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
            work => work.RecordPlan(assignments));
    }

    public void StartAssignment(
        Guid executionId,
        Guid assignmentId)
    {
        UpdateWork(
            executionId,
            work => work.StartAssignment(assignmentId));
    }

    public void FinishAssignment(
        Guid executionId,
        Guid assignmentId,
        WorkAssignmentStatus outcome,
        EscalationReason? escalationReason = null)
    {
        UpdateWork(
            executionId,
            work => work.FinishAssignment(
                assignmentId,
                outcome,
                escalationReason));
    }

    private void UpdateWork(
        Guid executionId,
        Func<WorkItem, WorkItem> update)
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

            _workItems[executionId] = update(work);
        }
    }
}