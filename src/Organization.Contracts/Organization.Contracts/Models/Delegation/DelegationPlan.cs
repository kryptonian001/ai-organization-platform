namespace Organization.Contracts.Models.Delegation;

public sealed record DelegationPlan(
    string Objective,
    string Rationale,
    bool RequiresDelegation,
    EmployeeAssignment[] Assignments
);