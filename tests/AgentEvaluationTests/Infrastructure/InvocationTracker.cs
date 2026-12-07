using System.Collections.Concurrent;
using Microsoft.Extensions.AI;

namespace AgentEvaluationTests.Infrastructure;

public sealed class InvocationTracker
{
    private readonly ConcurrentQueue<AgentInvocation>
        _invocations = new();

    private long _sequence;

    public void Record(
        string employeeRole,
        IEnumerable<ChatMessage> messages,
        CancellationToken cancellationToken)
    {
        var invocation = new AgentInvocation(
            Sequence: Interlocked.Increment(ref _sequence),
            EmployeeRole: employeeRole,
            Messages: messages
                .Select(message => message.Text ?? string.Empty)
                .ToArray(),
            InvokedAt: DateTimeOffset.UtcNow,
            CancellationRequested:
                cancellationToken.IsCancellationRequested);

        _invocations.Enqueue(invocation);
    }

    public IReadOnlyList<AgentInvocation> GetInvocations()
    {
        return _invocations
            .OrderBy(invocation => invocation.Sequence)
            .ToArray();
    }

    public IReadOnlyList<AgentInvocation> GetInvocations(
        string employeeRole)
    {
        return GetInvocations()
            .Where(invocation =>
                invocation.EmployeeRole == employeeRole)
            .ToArray();
    }

    public int Count(string employeeRole)
    {
        return _invocations.Count(invocation =>
            invocation.EmployeeRole == employeeRole);
    }

    public int TotalCount => _invocations.Count;
}