namespace Organization.Domain.Employees;

public sealed class Employee
{
    public Employee(
        string id,
        EmployeeRole role,
        bool isActive)
    {
        Id = ValidateIdentity(id);

        if (!Enum.IsDefined(role))
        {
            throw new ArgumentOutOfRangeException(nameof(role));
        }

        Role = role;
        IsActive = isActive;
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
