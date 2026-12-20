using System.Collections.Frozen;

namespace Organization.Domain.Employees;

public sealed class Employee
{
    public FrozenSet<EmployeeCapability> ConfiguredCapabilities { get; }

    public Employee(
        string id,
        EmployeeRole role,
        bool isActive,
        IEnumerable<EmployeeCapability> configuredCapabilities)
    {
        Id = ValidateIdentity(id);

        if (!Enum.IsDefined(role))
        {
            throw new ArgumentOutOfRangeException(nameof(role));
        }

        ArgumentNullException.ThrowIfNull(
            configuredCapabilities);

        var capabilities = configuredCapabilities.ToArray();

        if(capabilities.Distinct().Count() != 
            capabilities.Length)
        {
            throw new ArgumentException(
                "Duplicate employee capabilities are prohibited.", nameof(configuredCapabilities));
        }

        foreach (var capability in capabilities)
        {
            if (!EmployeeCapabilityPolicy.IsRoleEligible(
                    role,
                    capability))
            {
                throw new ArgumentException(
                    $"Capability '{capability}' is not permitted " +
                    $"for employee role '{role}'.",
                    nameof(configuredCapabilities));
            }
        }

        Role = role;
        IsActive = isActive;

        ConfiguredCapabilities = capabilities.ToFrozenSet();
    }

    public string Id { get; }

    public EmployeeRole Role { get; }

    public bool IsActive { get; }

    public string AgentKey => Role.ToString();

    internal static string ValidateIdentity(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        if (value != value.Trim() ||
            value.Any(char.IsControl) ||
            !value.IsNormalized())
        {
            throw new ArgumentException(
                "Identity must be canonical.",
                nameof(value));
        }

        return value;
    }
}
