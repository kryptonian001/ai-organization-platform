using System.Collections.Frozen;

namespace Organization.Domain.Employees;

public sealed class EmployeeDirectory
{
    private readonly FrozenDictionary<string, Employee>
        _employeesByAgentKey;

    public EmployeeDirectory(
        string organizationId,
        IEnumerable<Employee> employees)
    {
        OrganizationId = Employee.ValidateIdentity(organizationId);

        ArgumentNullException.ThrowIfNull(employees);

        var records = employees.ToArray();

        var expectedRoles =
            Enum.GetValues<EmployeeRole>().ToHashSet();

        if (records.Length != expectedRoles.Count ||
            records.Select(e => e.Role)
                .ToHashSet()
                .SetEquals(expectedRoles) == false)
        {
            throw new ArgumentException(
                "The directory must contain exactly one employee " +
                "for each supported role.");
        }

        if (records.Select(e => e.Id)
                .Distinct(StringComparer.Ordinal)
                .Count() != records.Length)
        {
            throw new ArgumentException(
                "Duplicate employee identities are prohibited.");
        }

        _employeesByAgentKey = records.ToFrozenDictionary(
            e => e.AgentKey,
            StringComparer.Ordinal);
    }

    public string OrganizationId { get; }

    public IReadOnlyCollection<Employee> Employees =>
        _employeesByAgentKey.Values;

    public Employee RequireActive(string agentKey)
    {
        if (!_employeesByAgentKey.TryGetValue(
                agentKey,
                out var employee))
        {
            throw new InvalidOperationException(
                "Unknown employee agent key.");
        }

        if (!employee.IsActive)
        {
            throw new InvalidOperationException(
                "Employee is inactive.");
        }

        return employee;
    }
}