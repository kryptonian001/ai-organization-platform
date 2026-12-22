using Organization.Application.Runtime;
using Organization.Contracts.Runtime;
using Organization.Domain.Executions;
using Organization.Domain.WorkItems;
using System.Collections.Immutable;

namespace Organization.Application.Interfaces.Runtime;

public interface IExecutionLifecycleStore
{
    ImmutableArray<ExecutionAuditEntry> GetAuditTrail(Guid executionId);

    ExecutionLifecycleRecord Start(
        Guid executionId,
        AdvisoryExecutionPurpose purpose,
        WorkItemSeed workItem,
        AdvisoryExecutionOrigin? origin = null);

    ExecutionLifecycleRecord Transition(
        Guid executionId,
        ExecutionLifecycleStatus next,
        ExecutionLifecycleReason reason);

    ExecutionLifecycleRecord? Get(Guid executionId);

    IReadOnlyList<ExecutionLifecycleRecord> GetAll();

    IReadOnlyList<ExecutionLifecycleRecord> GetHistory(
        Guid executionId);

    WorkItemSnapshot? GetWorkItem(Guid executionId);

    void RecordPlan(
        Guid executionId,
        IEnumerable<WorkAssignment> assignments);

    void StartAssignment(
        Guid executionId,
        Guid assignmentId);

    void FinishAssignment(
        Guid executionId,
        Guid assignmentId,
        WorkAssignmentStatus outcome,
        EscalationReason? escalationReason = null);
}