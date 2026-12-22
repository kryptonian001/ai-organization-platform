using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Usage;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;

namespace Agents.Runtime.Context;

public sealed class DirectoryEmployeeExecutionContext(
    EmployeeDirectory directory,
    IUsageExecutionContext executionContext,
    string registeredAgentKey)
    : IEmployeeExecutionContext
{
    public EmployeeExecutionSnapshot Capture()
    {
        var employee =
            directory.RequireActive(registeredAgentKey);

        return new EmployeeExecutionSnapshot(
            directory.OrganizationId,
            employee.Id,
            employee.AgentKey,
            executionContext.GetExecutionScopeSnapshot());
    }
}