using Organization.Contracts.Financial;

namespace Organization.Application.Interfaces.Usage;

public interface IUsageExecutionContext
{
    IDisposable BeginScope(
        Guid executionId,
        Guid? assignmentId = null);

    UsageExecutionContextSnapshot GetCurrentSnapshot();
}
