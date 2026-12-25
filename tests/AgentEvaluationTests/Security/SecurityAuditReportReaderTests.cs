using AgentEvaluationTests.Infrastructure;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Security;
using Organization.Application.Interfaces.Usage;
using Organization.Application.Runtime;
using Organization.Application.Security;
using Organization.Application.Services.Runtime;
using Organization.Application.Services.Security;
using Organization.Contracts.Runtime;
using Organization.Contracts.Usage;
using Organization.Domain.Executions;
using Organization.Domain.WorkItems;
using Organization.Infrastructure.Runtime;
using Organization.Infrastructure.Security;
using Organization.Infrastructure.Usage;

namespace AgentEvaluationTests.Security;

public sealed class SecurityAuditReportReaderTests
{
    private static readonly DateTimeOffset Occurred = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static ToolAuditEntry Event(Guid? executionId, ToolAuditOutcome outcome, string reason = "Synthetic") => new(
        Guid.NewGuid(), Occurred, "synthetic-organization", "employee-sre", "SRE", executionId,
        null, "synthetic-tool", "synthetic-repo", outcome, reason, ToolAuditEvidenceIntegrity.IntegrityVersion);

    private static (InMemoryExecutionLifecycleStore Lifecycle, InMemoryUsageRecorder Usage, Guid ExecutionId, Guid AssignmentId) KnownExecution()
    {
        var lifecycle = new InMemoryExecutionLifecycleStore(new FixedTimeProvider(Occurred));
        var usage = new InMemoryUsageRecorder();
        var executionId = Guid.NewGuid();
        lifecycle.Start(executionId, AdvisoryExecutionPurpose.Delegation,
            new WorkItemSeed("synthetic-organization", "Synthetic incident") ,
            new AdvisoryExecutionOrigin("local-human-operator", AdvisoryExecutionPurpose.Delegation));
        var assignment = new WorkAssignment(Guid.NewGuid(), 1, "employee-cto", "employee-sre", "SRE", "Synthetic", "Synthetic", ["criterion"], [], WorkAssignmentStatus.Planned);
        lifecycle.RecordPlan(executionId, [assignment]);
        lifecycle.StartAssignment(executionId, assignment.AssignmentId);
        lifecycle.FinishAssignment(executionId, assignment.AssignmentId, WorkAssignmentStatus.Completed);
        lifecycle.Transition(executionId, ExecutionLifecycleStatus.Completed, ExecutionLifecycleReason.AdvisoryCompleted);
        usage.Record(new TokenUsageRecord(Guid.NewGuid(), executionId, assignment.AssignmentId, "SRE", "synthetic-provider", "synthetic-model", null,
            10, 5, 15, null, Occurred, Occurred.AddSeconds(1), TimeSpan.FromSeconds(1), UsageExecutionStatus.Completed,
            null, false, null, null, null, null, null, null, null, "employee-sre", null, null, "synthetic-organization") );
        return (lifecycle, usage, executionId, assignment.AssignmentId);
    }

    [Fact]
    public void AUDIT_001_KnownExecutionIncludesLifecycleAssignmentAndUsageCorrelationEvidence()
    {
        var (lifecycle, usage, executionId, _) = KnownExecution();
        var journal = new InMemoryToolAuditJournal();
        journal.Append(Event(executionId, ToolAuditOutcome.Completed, "AuthorizedSyntheticAction"));
        var reader = new SecurityAuditReportReader(journal, new ExecutionAuditReader(lifecycle, usage));
        var report = Assert.IsType<SecurityAuditReport>(reader.Get(executionId));
        Assert.NotNull(report.ExecutionAudit);
        Assert.NotEmpty(report.ExecutionAudit.Events);
        Assert.NotEmpty(report.ExecutionAudit.UsageReferences);
        Assert.Equal(executionId, report.ExecutionAudit.ExecutionId);
        Assert.Single(report.SecurityEvents);
        Assert.True(report.JournalIntegrityVerified);
    }

    [Fact]
    public void AUDIT_002_ExecutionFilteringExcludesOtherAndUnboundEvents()
    {
        var (lifecycle, usage, executionId, _) = KnownExecution();
        var journal = new InMemoryToolAuditJournal();
        journal.Append(Event(executionId, ToolAuditOutcome.Completed));
        journal.Append(Event(Guid.NewGuid(), ToolAuditOutcome.Denied));
        journal.Append(Event(null, ToolAuditOutcome.Failed));
        var reader = new SecurityAuditReportReader(journal, new ExecutionAuditReader(lifecycle, usage));
        var report = Assert.IsType<SecurityAuditReport>(reader.Get(executionId));
        Assert.Single(report.SecurityEvents);
        Assert.Equal(executionId, Assert.Single(report.SecurityEvents).Entry.ExecutionId);
    }

    [Fact]
    public void AUDIT_003_UnboundReportContainsOnlyNullExecutionEvents()
    {
        var (lifecycle, usage, _, _) = KnownExecution();
        var journal = new InMemoryToolAuditJournal();
        journal.Append(Event(null, ToolAuditOutcome.Denied));
        journal.Append(Event(Guid.NewGuid(), ToolAuditOutcome.Completed));
        var reader = new SecurityAuditReportReader(journal, new ExecutionAuditReader(lifecycle, usage));
        var report = reader.GetUnbound();
        Assert.Null(report.ExecutionId);
        Assert.Null(report.ExecutionAudit);
        Assert.Single(report.SecurityEvents);
        Assert.Null(Assert.Single(report.SecurityEvents).Entry.ExecutionId);
    }

    [Fact]
    public void AUDIT_004_UnknownExecutionReturnsNull()
    {
        var (lifecycle, usage, _, _) = KnownExecution();
        var reader = new SecurityAuditReportReader(new InMemoryToolAuditJournal(), new ExecutionAuditReader(lifecycle, usage));
        Assert.Null(reader.Get(Guid.NewGuid()));
    }

    [Fact]
    public void AUDIT_005_EmptyExecutionIdThrowsArgumentException()
    {
        var (lifecycle, usage, _, _) = KnownExecution();
        var reader = new SecurityAuditReportReader(new InMemoryToolAuditJournal(), new ExecutionAuditReader(lifecycle, usage));
        var ex = Assert.Throws<ArgumentException>(() => reader.Get(Guid.Empty));
        Assert.Equal("Execution ID is required. (Parameter 'executionId')", ex.Message);
    }

    [Fact]
    public void AUDIT_006_JournalWithoutEvidenceReaderIsRejectedExactly()
    {
        IToolAuditJournal journal = new JournalOnly();
        var lifecycle = new InMemoryExecutionLifecycleStore(new FixedTimeProvider(Occurred));
        var executionId = Guid.NewGuid();
        lifecycle.Start(executionId, AdvisoryExecutionPurpose.Delegation, new WorkItemSeed("synthetic-organization", "Synthetic"), new AdvisoryExecutionOrigin("local-human-operator", AdvisoryExecutionPurpose.Delegation));
        var reader = new SecurityAuditReportReader(journal, new ExecutionAuditReader(lifecycle, new InMemoryUsageRecorder()));
        var ex = Assert.Throws<InvalidOperationException>(() => reader.GetUnbound());
        Assert.Equal("Security audit evidence unavailable.", ex.Message);
    }

    [Fact]
    public void AUDIT_007_InvalidChainIsRejectedOutsideRequestedExecutionExactly()
    {
        var (lifecycle, usage, executionId, _) = KnownExecution();
        var journal = new InMemoryToolAuditJournal();
        journal.Append(Event(executionId, ToolAuditOutcome.Completed));
        journal.Append(Event(Guid.NewGuid(), ToolAuditOutcome.Failed));
        var evidence = journal.GetEvidence();
        var corrupted = evidence.Entries[1].Entry with { Reason = "TamperedOutsideRequestedExecution" };
        var tamperedReader = new SecurityAuditReportReader(new TamperedEvidenceJournal(evidence with
        {
            Entries = System.Collections.Immutable.ImmutableArray.Create(evidence.Entries[0], evidence.Entries[1] with { Entry = corrupted })
        }), new ExecutionAuditReader(lifecycle, usage));
        var ex = Assert.Throws<InvalidOperationException>(() => tamperedReader.Get(executionId));
        Assert.Equal("Security audit integrity verification failed.", ex.Message);
    }

    [Fact]
    public void AUDIT_008_ReviewEventsContainOnlyDeniedAndFailed()
    {
        var (lifecycle, usage, executionId, _) = KnownExecution();
        var journal = new InMemoryToolAuditJournal();
        foreach (var outcome in new[] { ToolAuditOutcome.Denied, ToolAuditOutcome.Failed, ToolAuditOutcome.Completed, ToolAuditOutcome.Authorized, ToolAuditOutcome.Cancelled })
            journal.Append(Event(executionId, outcome));
        var reader = new SecurityAuditReportReader(journal, new ExecutionAuditReader(lifecycle, usage));
        var report = Assert.IsType<SecurityAuditReport>(reader.Get(executionId));
        Assert.Equal(new[] { ToolAuditOutcome.Denied, ToolAuditOutcome.Failed }, report.ReviewEvents.Select(item => item.Entry.Outcome));
        Assert.DoesNotContain(report.ReviewEvents, item => item.Entry.Outcome is ToolAuditOutcome.Completed or ToolAuditOutcome.Authorized or ToolAuditOutcome.Cancelled);
    }

    [Fact]
    public void AUDIT_009_EmptyValidUnboundReportHasGenesisIntegrityAndZeroEntries()
    {
        var lifecycle = new InMemoryExecutionLifecycleStore(new FixedTimeProvider(Occurred));
        var journal = new InMemoryToolAuditJournal();
        var reader = new SecurityAuditReportReader(journal, new ExecutionAuditReader(lifecycle, new InMemoryUsageRecorder()));
        var report = reader.GetUnbound();
        Assert.True(report.JournalIntegrityVerified);
        Assert.Equal(0, report.JournalEntryCount);
        Assert.Equal(ToolAuditEvidenceIntegrity.GenesisHash, report.JournalHeadHash);
        Assert.Empty(report.SecurityEvents);
        Assert.Empty(report.ReviewEvents);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class JournalOnly : IToolAuditJournal
    {
        private readonly List<ToolAuditEntry> _entries = [];
        public void Append(ToolAuditEntry entry) => _entries.Add(entry);
        public IReadOnlyList<ToolAuditEntry> GetEntries() => _entries.ToArray();
    }

    private sealed class TamperedEvidenceJournal(ToolAuditEvidenceSnapshot snapshot) : IToolAuditJournal, IToolAuditEvidenceReader
    {
        public void Append(ToolAuditEntry entry) { }
        public IReadOnlyList<ToolAuditEntry> GetEntries() => snapshot.Entries.Select(item => item.Entry).ToArray();
        public ToolAuditEvidenceSnapshot GetEvidence() => snapshot;
    }
}
