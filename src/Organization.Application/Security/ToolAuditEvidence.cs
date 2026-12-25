using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;

namespace Organization.Application.Security;

public sealed record ToolAuditEvidenceEntry(
    long Sequence,
    string PreviousHash,
    string Hash,
    ToolAuditEntry Entry);

public sealed record ToolAuditEvidenceSnapshot(
    ImmutableArray<ToolAuditEvidenceEntry> Entries,
    long EntryCount,
    string HeadHash);

public static class ToolAuditEvidenceIntegrity
{
    public static readonly string GenesisHash =
        new('0', 64);

    public const string IntegrityVersion =
        "SEC-008-v1";

    public static string ComputeHash(
        long sequence,
        string previousHash,
        ToolAuditEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var payload = new HashPayload(
            IntegrityVersion,
            sequence,
            previousHash,
            entry);

        var bytes =
            JsonSerializer.SerializeToUtf8Bytes(payload);

        return Convert.ToHexString(
                SHA256.HashData(bytes))
            .ToLowerInvariant();
    }

    public static bool Verify(
        ToolAuditEvidenceSnapshot snapshot)
    {
        if (snapshot is null ||
            snapshot.Entries.IsDefault ||
            snapshot.EntryCount != snapshot.Entries.Length)
        {
            return false;
        }

        var previousHash = GenesisHash;
        long expectedSequence = 1;

        foreach (var item in snapshot.Entries)
        {
            if (item is null ||
                item.Entry is null ||
                item.Sequence != expectedSequence ||
                !StringComparer.Ordinal.Equals(
                    item.PreviousHash,
                    previousHash))
            {
                return false;
            }

            var expectedHash = ComputeHash(
                item.Sequence,
                item.PreviousHash,
                item.Entry);

            if (!StringComparer.Ordinal.Equals(
                    item.Hash,
                    expectedHash))
            {
                return false;
            }

            previousHash = item.Hash;
            expectedSequence++;
        }

        return StringComparer.Ordinal.Equals(
            snapshot.HeadHash,
            previousHash);
    }

    private sealed record HashPayload(
        string Version,
        long Sequence,
        string PreviousHash,
        ToolAuditEntry Entry);
}