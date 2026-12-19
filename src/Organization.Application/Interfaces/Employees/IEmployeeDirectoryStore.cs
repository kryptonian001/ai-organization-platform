using Organization.Domain.Employees;

namespace Organization.Application.Interfaces.Employees;

public interface IEmployeeDirectoryStore
{
    EmployeeDirectory Load();
}