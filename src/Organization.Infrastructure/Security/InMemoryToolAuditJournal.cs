using System.Collections.Immutable;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;

namespace Organization.Infrastructure.Security;

public sealed class InMemoryToolAuditJournal
    : IToolAuditJournal,
      IToolAuditEvidenceReader
{
    private readonly object _sync = new();

    private readonly List<ToolAuditEvidenceEntry>
        _entries = [];

    private string _headHash =
        ToolAuditEvidenceIntegrity.GenesisHash;

    public void Append(ToolAuditEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        lock (_sync)
        {
            var sequence = (long)_entries.Count + 1;

            var hash =
                ToolAuditEvidenceIntegrity.ComputeHash(
                    sequence,
                    _headHash,
                    entry);

            var evidence = new ToolAuditEvidenceEntry(
                sequence,
                _headHash,
                hash,
                entry);

            _entries.Add(evidence);
            _headHash = hash;
        }
    }

    public IReadOnlyList<ToolAuditEntry> GetEntries()
    {
        lock (_sync)
        {
            return _entries
                .Select(item => item.Entry)
                .ToArray();
        }
    }

    public ToolAuditEvidenceSnapshot GetEvidence()
    {
        lock (_sync)
        {
            return new ToolAuditEvidenceSnapshot(
                _entries.ToImmutableArray(),
                _entries.Count,
                _headHash);
        }
    }
}