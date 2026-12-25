using System.Collections.Immutable;
using Organization.Application.Runtime;

namespace Organization.Application.Security;

public sealed record SecurityAuditReport(
    Guid? ExecutionId,
    ExecutionAuditReport? ExecutionAudit,
    ImmutableArray<ToolAuditEvidenceEntry> SecurityEvents,
    ImmutableArray<ToolAuditEvidenceEntry> ReviewEvents,
    long JournalEntryCount,
    string JournalHeadHash,
    bool JournalIntegrityVerified);