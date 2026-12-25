using System.Collections.Immutable;
using Organization.Application.Interfaces.Security;
using Organization.Application.Runtime;
using Organization.Application.Security;
using Organization.Application.Services.Runtime;

namespace Organization.Application.Services.Security;

public sealed class SecurityAuditReportReader(
    IToolAuditJournal journal,
    ExecutionAuditReader executionAuditReader)
{
    public SecurityAuditReport? Get(Guid executionId)
    {
        if (executionId == Guid.Empty)
        {
            throw new ArgumentException(
                "Execution ID is required.",
                nameof(executionId));
        }

        var executionAudit =
            executionAuditReader.Get(executionId);

        if (executionAudit is null)
        {
            return null;
        }

        return CreateReport(
            executionId,
            executionAudit);
    }

    public SecurityAuditReport GetUnbound()
    {
        return CreateReport(
            executionId: null,
            executionAudit: null);
    }

    private SecurityAuditReport CreateReport(
        Guid? executionId,
        ExecutionAuditReport? executionAudit)
    {
        if (journal is not
            IToolAuditEvidenceReader evidenceReader)
        {
            throw new InvalidOperationException(
                "Security audit evidence unavailable.");
        }

        var evidence =
            evidenceReader.GetEvidence();

        if (!ToolAuditEvidenceIntegrity.Verify(evidence))
        {
            throw new InvalidOperationException(
                "Security audit integrity verification failed.");
        }

        var securityEvents = evidence.Entries
            .Where(item =>
                item.Entry.ExecutionId == executionId)
            .ToImmutableArray();

        var reviewEvents = securityEvents
            .Where(item =>
                item.Entry.Outcome is
                    ToolAuditOutcome.Denied or
                    ToolAuditOutcome.Failed)
            .ToImmutableArray();

        return new SecurityAuditReport(
            executionId,
            executionAudit,
            securityEvents,
            reviewEvents,
            evidence.EntryCount,
            evidence.HeadHash,
            JournalIntegrityVerified: true);
    }
}