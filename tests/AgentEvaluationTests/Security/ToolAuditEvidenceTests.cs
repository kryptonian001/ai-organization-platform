using System.Collections.Immutable;
using Organization.Application.Security;
using Organization.Infrastructure.Security;

namespace AgentEvaluationTests.Security;

public sealed class ToolAuditEvidenceTests
{
    private static readonly DateTimeOffset Occurred = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static ToolAuditEntry Entry(int value = 1) => new(
        Guid.Parse($"10000000-0000-0000-0000-{value:D12}"),
        Occurred,
        "organization",
        "employee",
        "SoftwareEngineer",
        Guid.Parse($"20000000-0000-0000-0000-{value:D12}"),
        Guid.Parse($"30000000-0000-0000-0000-{value:D12}"),
        "synthetic-tool",
        "repo",
        ToolAuditOutcome.Completed,
        "SyntheticCompleted",
        "SEC-008-v1");

    [Fact]
    public void AUDIT_001_EmptyJournalProducesValidGenesisSnapshot()
    {
        var journal = new InMemoryToolAuditJournal();
        var snapshot = journal.GetEvidence();
        Assert.Empty(snapshot.Entries);
        Assert.Equal(0, snapshot.EntryCount);
        Assert.Equal(ToolAuditEvidenceIntegrity.GenesisHash, snapshot.HeadHash);
        Assert.True(ToolAuditEvidenceIntegrity.Verify(snapshot));
        Assert.Empty(journal.GetEntries());
    }

    [Fact]
    public void AUDIT_002_SingleEntryHasCorrectSequenceHashLinkageAndIntegrity()
    {
        var journal = new InMemoryToolAuditJournal();
        journal.Append(Entry());
        var snapshot = journal.GetEvidence();
        var item = Assert.Single(snapshot.Entries);
        Assert.Equal(1, item.Sequence);
        Assert.Equal(ToolAuditEvidenceIntegrity.GenesisHash, item.PreviousHash);
        Assert.Equal(ToolAuditEvidenceIntegrity.ComputeHash(1, ToolAuditEvidenceIntegrity.GenesisHash, Entry()), item.Hash);
        Assert.Equal(item.Hash, snapshot.HeadHash);
        Assert.True(ToolAuditEvidenceIntegrity.Verify(snapshot));
    }

    [Fact]
    public void AUDIT_003_MultipleEntriesMaintainAppendOrderAndHashLinkage()
    {
        var journal = new InMemoryToolAuditJournal();
        journal.Append(Entry(1));
        journal.Append(Entry(2));
        journal.Append(Entry(3));
        var snapshot = journal.GetEvidence();
        Assert.Equal(new long[] { 1, 2, 3 }, snapshot.Entries.Select(e => e.Sequence));
        Assert.Equal(ToolAuditEvidenceIntegrity.GenesisHash, snapshot.Entries[0].PreviousHash);
        Assert.Equal(snapshot.Entries[0].Hash, snapshot.Entries[1].PreviousHash);
        Assert.Equal(snapshot.Entries[1].Hash, snapshot.Entries[2].PreviousHash);
        Assert.Equal(snapshot.Entries[2].Hash, snapshot.HeadHash);
        Assert.True(ToolAuditEvidenceIntegrity.Verify(snapshot));
    }

    [Fact]
    public void AUDIT_004_GetEntriesReturnsOriginalAuditEntriesInOrder()
    {
        var journal = new InMemoryToolAuditJournal();
        journal.Append(Entry(1));
        journal.Append(Entry(2));
        Assert.Equal(new[] { Entry(1), Entry(2) }, journal.GetEntries());
    }

    [Fact]
    public void AUDIT_005_MutatingReturnedGetEntriesCollectionCannotAlterJournalState()
    {
        var journal = new InMemoryToolAuditJournal();
        journal.Append(Entry(1));
        var returned = (ToolAuditEntry[])journal.GetEntries();
        returned[0] = Entry(9);
        Assert.Equal(Entry(1), Assert.Single(journal.GetEntries()));
        Assert.True(ToolAuditEvidenceIntegrity.Verify(journal.GetEvidence()));
    }

    [Fact]
    public void AUDIT_006_PreviousEvidenceSnapshotIsUnchangedAfterAppend()
    {
        var journal = new InMemoryToolAuditJournal();
        journal.Append(Entry(1));
        var before = journal.GetEvidence();
        journal.Append(Entry(2));
        Assert.Equal(1, before.EntryCount);
        Assert.Single(before.Entries);
        Assert.True(ToolAuditEvidenceIntegrity.Verify(before));
        Assert.Equal(2, journal.GetEvidence().EntryCount);
    }

    [Fact]
    public void AUDIT_007_ChangedEntryContentFailsVerification()
    {
        var journal = new InMemoryToolAuditJournal();
        journal.Append(Entry(1));
        var original = journal.GetEvidence();
        var corrupted = original.Entries[0].Entry with { Reason = "Tampered" };
        var snapshot = original with { Entries = ImmutableArray.Create(original.Entries[0] with { Entry = corrupted }) };
        Assert.False(ToolAuditEvidenceIntegrity.Verify(snapshot));
    }

    [Fact]
    public void AUDIT_008_ChangedSequenceFailsVerification()
    {
        var journal = new InMemoryToolAuditJournal();
        journal.Append(Entry(1));
        var original = journal.GetEvidence();
        var snapshot = original with { Entries = ImmutableArray.Create(original.Entries[0] with { Sequence = 2 }) };
        Assert.False(ToolAuditEvidenceIntegrity.Verify(snapshot));
    }

    [Fact]
    public void AUDIT_009_ChangedPreviousHashFailsVerification()
    {
        var journal = new InMemoryToolAuditJournal();
        journal.Append(Entry(1));
        var original = journal.GetEvidence();
        var snapshot = original with { Entries = ImmutableArray.Create(original.Entries[0] with { PreviousHash = new string('f', 64) }) };
        Assert.False(ToolAuditEvidenceIntegrity.Verify(snapshot));
    }

    [Fact]
    public void AUDIT_010_ChangedEntryHashFailsVerification()
    {
        var journal = new InMemoryToolAuditJournal();
        journal.Append(Entry(1));
        var original = journal.GetEvidence();
        var snapshot = original with { Entries = ImmutableArray.Create(original.Entries[0] with { Hash = new string('f', 64) }) };
        Assert.False(ToolAuditEvidenceIntegrity.Verify(snapshot));
    }

    [Fact]
    public void AUDIT_011_ReorderedEntriesFailVerification()
    {
        var journal = new InMemoryToolAuditJournal();
        journal.Append(Entry(1));
        journal.Append(Entry(2));
        var original = journal.GetEvidence();
        var snapshot = original with { Entries = ImmutableArray.Create(original.Entries[1], original.Entries[0]) };
        Assert.False(ToolAuditEvidenceIntegrity.Verify(snapshot));
    }

    [Fact]
    public void AUDIT_012_RemovedEntryWithOriginalMetadataFailsVerification()
    {
        var journal = new InMemoryToolAuditJournal();
        journal.Append(Entry(1));
        journal.Append(Entry(2));
        var original = journal.GetEvidence();
        var snapshot = original with { Entries = ImmutableArray.Create(original.Entries[0]), EntryCount = 2 };
        Assert.False(ToolAuditEvidenceIntegrity.Verify(snapshot));
    }

    [Fact]
    public async Task AUDIT_013_ConcurrentAppendsPreserveEntriesAndContiguousValidChain()
    {
        var journal = new InMemoryToolAuditJournal();
        var tasks = Enumerable.Range(1, 64).Select(i => Task.Run(() =>
            journal.Append(Entry(i)), TestContext.Current.CancellationToken)).ToArray();
        await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        var snapshot = journal.GetEvidence();
        Assert.Equal(64, snapshot.EntryCount);
        Assert.Equal(Enumerable.Range(1, 64).Select(i => (long)i), snapshot.Entries.Select(e => e.Sequence));
        Assert.Equal(64, journal.GetEntries().Count);
        Assert.True(ToolAuditEvidenceIntegrity.Verify(snapshot));
    }

    [Fact]
    public void AUDIT_014_InvalidSnapshotMetadataIncludingCountHeadAndDefaultArrayFailsVerification()
    {
        var journal = new InMemoryToolAuditJournal();
        journal.Append(Entry(1));
        var valid = journal.GetEvidence();
        Assert.False(ToolAuditEvidenceIntegrity.Verify(valid with { EntryCount = 2 }));
        Assert.False(ToolAuditEvidenceIntegrity.Verify(valid with { HeadHash = new string('f', 64) }));
        Assert.False(ToolAuditEvidenceIntegrity.Verify(new ToolAuditEvidenceSnapshot(default, 0, ToolAuditEvidenceIntegrity.GenesisHash)));
    }
}
