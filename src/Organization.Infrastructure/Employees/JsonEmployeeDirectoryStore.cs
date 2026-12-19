using Organization.Application.Interfaces.Employees;
using Organization.Domain.Employees;
using System;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Text;
using System.Text.Json;

namespace Organization.Infrastructure.Employees;

public sealed class JsonEmployeeDirectoryStore : IEmployeeDirectoryStore
{
    private readonly string _path;

    public JsonEmployeeDirectoryStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (!Path.IsPathFullyQualified(path))
        {
            throw new ArgumentException(
                "Employee manifest requires an absolute path.",
                nameof(path));
        }

        _path = path;
    }

    public EmployeeDirectory Load()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(_path));

        var root = document.RootElement;

        RequiredProperties(root, "OrganizationId", "Employees");

        var organizationId = root.GetProperty("OrganizationId").GetString() ??
            throw new InvalidDataException("Organization ID is required");

        var employees = new List<Employee>();

        foreach(var item in root.GetProperty("Employees").EnumerateArray())
        {
            RequiredProperties(item, "Id", "Role", "IsActive");

            var id = item.GetProperty("Id").GetString() ??
                throw new InvalidDataException("Employee ID is required");

            var roleName = item.GetProperty("Role").GetString();

            if (!Enum.TryParse<EmployeeRole>(roleName, false, out var role) ||
                role.ToString() != roleName)
            {
                throw new InvalidDataException("Invalid employee role");
            }

            employees.Add(new Employee(id, role, item.GetProperty("IsActive").GetBoolean()));
        }

        return new EmployeeDirectory(organizationId, employees);
    }

    private static void RequiredProperties(JsonElement element, params string[] expected)
    {
        var properties = element.EnumerateObject()
                                .Select(p => p.Name)
                                .ToArray();

        if (properties.Length != expected.Length ||
            !properties.ToHashSet(StringComparer.Ordinal).SetEquals(expected))
        {
            throw new InvalidDataException("Missing, duplicate or unexpected employee manifest properties");
        }
    }
}
