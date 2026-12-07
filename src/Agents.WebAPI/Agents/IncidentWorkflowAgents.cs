using Agents.WebAPI.Agents;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Hosting;
using Microsoft.Extensions.AI;

public static class IncidentWorkflowAgents
{
    public static WebApplicationBuilder AddIncidentWorkflowAgents(
        this WebApplicationBuilder builder)
    {
        builder.AddAIAgent(AgentRoles.SRE.Name, (sp, name) =>
        {
            var chatClient = sp.GetRequiredKeyedService<IChatClient>(
                name);

            return new ChatClientAgent(
                chatClient,
                name: name,
                instructions: AgentRoles.SRE.Insructions);
        });

        builder.AddAIAgent(AgentRoles.QAEngineer.Name, (sp, name) =>
        {
            var chatClient = sp.GetRequiredKeyedService<IChatClient>(
                name);

            return new ChatClientAgent(
                chatClient,
                name: name,
                instructions: AgentRoles.QAEngineer.Insructions);
        });

        builder.AddAIAgent(AgentRoles.SoftwareEngineer.Name, (sp, name) =>
        {
            var chatClient = sp.GetRequiredKeyedService<IChatClient>(
                name);

            return new ChatClientAgent(
                chatClient,
                name: name,
                instructions: AgentRoles.SoftwareEngineer.Insructions);
        });

        return builder;
    }
}