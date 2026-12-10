using Organization.Contracts.Models;
using System.ComponentModel;

namespace Organization.Contracts.Tools
{
    public static class OrganizationTools
    {
        [Description(
            "Retrieves current organizational information, " +
            "including employees, budget and objectives.")]
        public static OrganizationInformation
            GetOrganizationInformation()
        {
            return new OrganizationInformation(
                Name: "AI Organization Platform",
                Owner: "Human CEO",
                EmployeeCount: 1,
                ActiveEmployees: ["CTO"],
                MonthlyAIBudget: 10.00m,
                CurrentObjective:
                    "Establish the organizational foundation.",
                ProductionDeploymentRequiresApproval: true
            );
        }

        [Description("Retrieves information about an employee by role.")]
        public static string GetEmployeeInformation([Description("The employee's organizational role.")]string role)
        {
            return role.ToUpperInvariant() switch
            {
                "CTO" => "CTO: Active, reports to Human CEO.",
                _ => $"No employee found with role '{role}'."
            };
        }


    }
}
