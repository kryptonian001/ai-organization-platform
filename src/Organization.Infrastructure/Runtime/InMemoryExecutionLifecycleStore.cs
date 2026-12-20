using Organization.Application.Exceptions;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Runtime;
using Organization.Contracts.Runtime;
using Organization.Domain.Executions;

namespace Organization.Infrastructure.Runtime;

public sealed class InMemoryExecutionLifecycleStore(
    TimeProvider timeProvider)
    : IExecutionLifecycleStore
{
    private readonly object _sync = new();

    private readonly Dictionary<
        Guid,
        List<ExecutionLifecycleRecord>>
        _history = [];

    private Guid? _activeExecutionId;

    public ExecutionLifecycleRecord Start(
        Guid executionId,
        AdvisoryExecutionPurpose purpose,
        AdvisoryExecutionOrigin? origin = null)
    {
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
}