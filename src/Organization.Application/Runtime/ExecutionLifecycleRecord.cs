using Organization.Contracts.Runtime;
using Organization.Domain.Executions;

namespace Organization.Application.Runtime;

public sealed record ExecutionLifecycleRecord(
    ExecutionLifecycle State,
    AdvisoryExecutionPurpose Purpose,
    string? InitiatingPrincipal);