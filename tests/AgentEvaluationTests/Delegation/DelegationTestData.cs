using AgentEvaluationTests.Infrastructure;
using Microsoft.Extensions.AI;
using Organization.Contracts.Models.Delegation;
using System.Text.Json;

namespace AgentEvaluationTests.Delegation;

public static class DelegationTestData
{
    public static EmployeeAssignment CreateAssignment(
        int sequence = 1,
        string employeeRole = "SRE")
    {
        return new EmployeeAssignment(
            Sequence: sequence,
            EmployeeRole: employeeRole,
            Title: "Investigate incident",
            Objective: "Identify potential causes.",
            AcceptanceCriteria:
            [
                "Document investigation findings."
            ],
            Constraints:
            [
                "Do not modify production systems."
            ]);
    }

    public static DelegationPlan CreatePlan(
        params EmployeeAssignment[] assignments)
    {
        return new DelegationPlan(
            Objective: "Investigate website failure.",
            Rationale: "Deterministic evaluation plan.",
            RequiresDelegation: assignments.Length > 0,
            Assignments: assignments);
    }

    public static void RegisterCto(
        AgentTestFixture fixture,
        DelegationPlan plan,
        string executiveAssessment =
            "Executive assessment completed.")
    {
        var invocationCount = 0;

        fixture.RegisterAgent(
            "CTO",
            (_, _, _) =>
            {
                var count = Interlocked.Increment(
                    ref invocationCount);

                ChatResponse response = count switch
                {
                    1 => MockChatClientFactory.CreateResponse(
                        JsonSerializer.Serialize(plan)),

                    2 => MockChatClientFactory.CreateResponse(
                        executiveAssessment),

                    _ => throw new InvalidOperationException(
                        "Unexpected CTO invocation.")
                };

                return Task.FromResult(response);
            });
    }

    public static void RegisterEmployees(
        AgentTestFixture fixture)
    {
        fixture.RegisterTextAgent(
            "SRE",
            "SRE investigation completed.");

        fixture.RegisterTextAgent(
            "SoftwareEngineer",
            "Software remediation proposal completed.");

        fixture.RegisterTextAgent(
            "QAEngineer",
            "Regression test plan completed.");
    }
}