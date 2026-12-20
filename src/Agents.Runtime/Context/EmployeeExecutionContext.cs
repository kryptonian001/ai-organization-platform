using Organization.Application.Interfaces.Runtime;
using Organization.Application.Interfaces.Usage;
using Organization.Application.Services.Employees;
using Organization.Contracts.Financial;
using Organization.Contracts.Runtime;
using Organization.Domain.Employees;

namespace Agents.Runtime.Context;

public sealed class EmployeeExecutionContext(
    EmployeeDirectory employeeDirectory,
    BudgetIdentityMapping identityMapping,
    IUsageExecutionContext usageExecutionContext,
    string registeredAgentKey)
    : IEmployeeExecutionContext
{
    public EmployeeExecutionSnapshot Capture()
    {
        var employee =
            EmployeeIdentityBinding.ResolveActive(
                employeeDirectory,
                identityMapping,
                registeredAgentKey);

        var scope =
            usageExecutionContext.GetExecutionScopeSnapshot();

        return new EmployeeExecutionSnapshot(
            employeeDirectory.OrganizationId,
            employee.Id,
            employee.AgentKey,
            scope);
    }
}