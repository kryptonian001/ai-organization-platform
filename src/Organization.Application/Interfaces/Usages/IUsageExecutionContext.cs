using Organization.Contracts.Financial;
using Organization.Contracts.Runtime;

namespace Organization.Application.Interfaces.Usage;

public interface IUsageExecutionContext
{
    IDisposable BeginScope(
        Guid executionId,
        Guid? assignmentId = null);

    IDisposable BeginAdvisoryScope(Guid executionId, AdvisoryExecutionOrigin origin);

    UsageExecutionContextSnapshot GetCurrentSnapshot();

    ExecutionScopeSnapshot GetExecutionScopeSnapshot();
}
