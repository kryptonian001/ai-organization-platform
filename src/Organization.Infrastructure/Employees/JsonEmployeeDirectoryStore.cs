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
            RequiredProperties(item, "Id", "Role", "IsActive", "Capabilities");

            var id = item.GetProperty("Id").GetString() ??
                throw new InvalidDataException("Employee ID is required");

            var roleName = item.GetProperty("Role").GetString();

            if (!Enum.TryParse<EmployeeRole>(roleName, false, out var role) ||
                role.ToString() != roleName)
            {
                throw new InvalidDataException("Invalid employee role");
            }

            var capabilities = ReadCapabilities(
                item.GetProperty("Capabilities"));

            employees.Add(new Employee(id, role, item.GetProperty("IsActive").GetBoolean(), capabilities));
        }

        return new EmployeeDirectory(organizationId, employees);
    }

    private EmployeeCapability[] ReadCapabilities(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Employee capabilties must be named values.");
        }

        var capabilities = new List<EmployeeCapability>();

        foreach(var item in element.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                throw new InvalidDataException("Employee capabilities must be named values.");
            }

            var name = item.GetString();

            if (!Enum.TryParse<EmployeeCapability>(
                name,
                ignoreCase: false,
                out var capability) ||
                !StringComparer.Ordinal.Equals(
                    capability.ToString(),
                    name))
            {
                throw new InvalidDataException("Unknown or noncanonical employee capability.");
            }

            capabilities.Add(capability);
        }

        return capabilities.ToArray();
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
