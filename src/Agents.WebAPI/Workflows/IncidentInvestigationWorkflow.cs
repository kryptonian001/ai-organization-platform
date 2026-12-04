using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Hosting;
using Microsoft.Agents.AI.Workflows;

public static class IncidentInvestigationWorkflow
{
    public static WebApplicationBuilder
        AddIncidentInvestigationWorkflow(
            this WebApplicationBuilder builder)
    {
        builder.AddWorkflow(
            "incident-investigation",
            (sp, key) =>
                AgentWorkflowBuilder.BuildSequential(
                    workflowName: key,
                    agents:
                    [
                        sp.GetRequiredKeyedService<AIAgent>(
                            "SRE"),

                        sp.GetRequiredKeyedService<AIAgent>(
                            "SoftwareEngineer"),

                        sp.GetRequiredKeyedService<AIAgent>(
                            "QAEngineer"),

                        sp.GetRequiredKeyedService<AIAgent>(
                            "CTO")
                    ]
                )
        ).AddAsAIAgent("incident-investigation-agent");

        return builder;
    }
}