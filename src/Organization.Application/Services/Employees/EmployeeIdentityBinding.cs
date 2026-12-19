using Organization.Contracts.Financial;
using Organization.Domain.Employees;

namespace Organization.Application.Services.Employees;

public static class EmployeeIdentityBinding
{
    public static void Validate(EmployeeDirectory direcotry, BudgetIdentityMapping mapping)
    {
        ArgumentNullException.ThrowIfNull(direcotry);
        ArgumentNullException.ThrowIfNull(mapping);


        if(!StringComparer.Ordinal.Equals(direcotry.OrganizationId, mapping.OrganizationId))
        {
            throw new InvalidOperationException("Organzationidentity mismatch");
        }

        if (direcotry.Employees.Count != mapping.AgentToEmployee.Count)
        {
            throw new InvalidOperationException("Employee identity mapping is incomplete");
        }

        foreach (var employee in direcotry.Employees)
        {
            if (!mapping.AgentToEmployee.TryGetValue(employee.AgentKey, out var mappedId) ||
                !StringComparer.Ordinal.Equals(employee.Id, mappedId))
            {
                throw new InvalidOperationException("Employee identity mapping mismatch");
            }
        }
    }
}