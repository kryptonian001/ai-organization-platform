namespace Organization.Contracts.Models.Delegation;

public sealed record EmployeeAssignment(
    int Sequence,
    string EmployeeRole,
    string Title,
    string Objective,
    string[] AcceptanceCriteria,
    string[] Constraints
);
