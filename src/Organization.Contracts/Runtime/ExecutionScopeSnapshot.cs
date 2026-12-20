using Organization.Contracts.Financial;

namespace Organization.Contracts.Runtime;

public sealed record ExecutionScopeSnapshot(
    UsageExecutionContextSnapshot Correlation,
    AdvisoryExecutionOrigin? Origin);