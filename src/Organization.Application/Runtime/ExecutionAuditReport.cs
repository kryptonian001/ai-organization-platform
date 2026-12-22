using System.Collections.Immutable;

namespace Organization.Application.Runtime;

public sealed record ExecutionAuditReport(
    Guid ExecutionId,
    ImmutableArray<ExecutionAuditEntry> Events,
    ImmutableArray<UsageAuditReference> UsageReferences);