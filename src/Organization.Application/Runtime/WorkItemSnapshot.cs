using Organization.Domain.WorkItems;

namespace Organization.Application.Runtime;

public sealed record WorkItemSnapshot(
    ExecutionLifecycleRecord Execution,
    WorkItem Work);