namespace Organization.Contracts.Models;

public sealed record OrganizationInformation(
string Name,
string Owner,
int EmployeeCount,
string[] ActiveEmployees,
decimal MonthlyAIBudget,
string CurrentObjective,
bool ProductionDeploymentRequiresApproval
);
