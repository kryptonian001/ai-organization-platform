using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Financial;

namespace Agents.Runtime.Context;

public sealed class UsageExecutionContext : IUsageExecutionContext
{
    private readonly AsyncLocal<ContextState?>
        _current = new();

    public ContextState? Current => _current.Value;

    public UsageExecutionContextSnapshot GetCurrentSnapshot()
    {
        var current = _current.Value;
        return new UsageExecutionContextSnapshot(
            current?.ExecutionId,
            current?.AssignmentId);
    }

    public IDisposable BeginScope(
        Guid executionId,
        Guid? assignmentId = null)
    {
        var previous = _current.Value;

        _current.Value = new ContextState(
            executionId,
            assignmentId);

        return new ContextScope(
            () => _current.Value = previous);
    }

    public sealed record ContextState(
        Guid ExecutionId,
        Guid? AssignmentId);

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