using System.Collections.Concurrent;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;

namespace Organization.Infrastructure.Security;

public sealed class InMemoryToolAuditJournal
    : IToolAuditJournal
{
    private readonly ConcurrentQueue<ToolAuditEntry>
        _entries = new();

    public void Append(ToolAuditEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        _entries.Enqueue(entry);
    }

    public IReadOnlyList<ToolAuditEntry> GetEntries()
    {
        return _entries.ToArray();
    }
}