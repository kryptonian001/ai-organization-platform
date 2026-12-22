using System.Collections.Immutable;
using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Usage;
using Organization.Application.Runtime;
using Organization.Contracts.Usage;

namespace Organization.Application.Services.Runtime;

public sealed class ExecutionAuditReader(
    IExecutionLifecycleStore lifecycleStore,
    IUsageRecorder usageRecorder)
{
    public ExecutionAuditReport? Get(Guid executionId)
    {
        var events =
            lifecycleStore.GetAuditTrail(executionId);

        if (events.IsDefaultOrEmpty)
        {
            return null;
        }

        var latest = events[^1];

        var usageReferences = usageRecorder
            .GetRecords(executionId)
            .Where(record =>
                record.ExecutionId == executionId)
            .Select(record =>
                new UsageAuditReference(
                    RequestId: record.RequestId,
                    ExecutionId: executionId,
                    AssignmentId: record.AssignmentId,
                    EmployeeIdentity:
                        record.EmployeeIdentity,
                    StartedAt: record.StartedAt,
                    CompletedAt: record.CompletedAt,
                    Status: record.Status,
                    CorrelationStatus:
                        ClassifyCorrelation(
                            record,
                            latest)))
            .ToImmutableArray();

        return new ExecutionAuditReport(
            executionId,
            events,
            usageReferences);
    }

    private static UsageCorrelationStatus ClassifyCorrelation(
        TokenUsageRecord usage,
        ExecutionAuditEntry audit)
    {
        if (string.IsNullOrWhiteSpace(
                usage.OrganizationIdentity))
        {
            return UsageCorrelationStatus
                .MissingOrganization;
        }

        if (!StringComparer.Ordinal.Equals(
                usage.OrganizationIdentity,
                audit.OrganizationId))
        {
            return UsageCorrelationStatus
                .OrganizationMismatch;
        }

        if (usage.AssignmentId is null)
        {
            return UsageCorrelationStatus.Unassigned;
        }

        var assignment = audit.Assignments
            .FirstOrDefault(candidate =>
                candidate.AssignmentId ==
                    usage.AssignmentId.Value);

        if (assignment is null)
        {
            return UsageCorrelationStatus
                .UnknownAssignment;
        }

        if (!StringComparer.Ordinal.Equals(
                assignment.EmployeeId,
                usage.EmployeeIdentity))
        {
            return UsageCorrelationStatus
                .EmployeeMismatch;
        }

        return UsageCorrelationStatus
            .MatchedAssignment;
    }
}