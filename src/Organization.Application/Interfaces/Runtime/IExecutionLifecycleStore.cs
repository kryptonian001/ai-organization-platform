using Organization.Application.Runtime;
using Organization.Contracts.Runtime;
using Organization.Domain.Executions;

namespace Organization.Application.Interfaces.Runtime;

public interface IExecutionLifecycleStore
{
    ExecutionLifecycleRecord Start(
        Guid executionId,
        AdvisoryExecutionPurpose purpose,
        AdvisoryExecutionOrigin? origin = null);

    ExecutionLifecycleRecord Transition(
        Guid executionId,
        ExecutionLifecycleStatus next,
        ExecutionLifecycleReason reason);

    ExecutionLifecycleRecord? Get(Guid executionId);

    IReadOnlyList<ExecutionLifecycleRecord> GetAll();

    IReadOnlyList<ExecutionLifecycleRecord> GetHistory(
        Guid executionId);
}