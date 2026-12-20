using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Financial;
using Organization.Contracts.Runtime;

namespace Agents.Runtime.Context;

public sealed class UsageExecutionContext
    : IUsageExecutionContext
{
    private readonly AsyncLocal<ContextState?>
        _current = new();

    public ContextState? Current =>
        _current.Value;

    public UsageExecutionContextSnapshot GetCurrentSnapshot()
    {
        var current = _current.Value;

        return new UsageExecutionContextSnapshot(
            current?.ExecutionId,
            current?.AssignmentId);
    }

    public ExecutionScopeSnapshot GetExecutionScopeSnapshot()
    {
        var current = _current.Value;

        return new ExecutionScopeSnapshot(
            new UsageExecutionContextSnapshot(
                current?.ExecutionId,
                current?.AssignmentId),

            current?.Origin);
    }

    public IDisposable BeginScope(
        Guid executionId,
        Guid? assignmentId = null)
    {
        var previous = _current.Value;

        var origin =
            previous?.ExecutionId == executionId
                ? previous.Origin
                : null;

        _current.Value = new ContextState(
            executionId,
            assignmentId,
            origin);

        return new ContextScope(
            () => _current.Value = previous);
    }

    public IDisposable BeginAdvisoryScope(
        Guid executionId,
        AdvisoryExecutionOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(origin);

        if (executionId == Guid.Empty)
        {
            throw new ArgumentException(
                "Execution ID is required.",
                nameof(executionId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(
            origin.InitiatingPrincipal);

        if (!Enum.IsDefined(origin.Purpose))
        {
            throw new ArgumentOutOfRangeException(
                nameof(origin),
                "Unsupported execution purpose.");
        }

        var previous = _current.Value;

        _current.Value = new ContextState(
            executionId,
            null,
            origin);

        return new ContextScope(
            () => _current.Value = previous);
    }

    public sealed record ContextState(
        Guid ExecutionId,
        Guid? AssignmentId,
        AdvisoryExecutionOrigin? Origin = null);

    private sealed class ContextScope(
        Action restore) : IDisposable
    {
        private Action? _restore = restore;

        public void Dispose()
        {
            Interlocked.Exchange(
                ref _restore,
                null)?.Invoke();
        }
    }
}