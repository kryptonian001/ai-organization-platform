using Organization.Application.Security;

namespace Organization.Application.Interfaces.Security;

public interface IToolAuditJournal
{
    void Append(ToolAuditEntry entry);

    IReadOnlyList<ToolAuditEntry> GetEntries();
}