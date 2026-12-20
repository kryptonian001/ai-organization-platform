using Organization.Contracts.Runtime;

namespace Organization.Application.Interfaces.Runtime;

public interface IEmployeeExecutionContext
{
    EmployeeExecutionSnapshot Capture();
}
