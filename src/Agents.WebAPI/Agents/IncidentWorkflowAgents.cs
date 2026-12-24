using Agents.WebAPI.Agents;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Hosting;
using Microsoft.Extensions.AI;
using Agents.WebAPI.Security;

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
                instructions: AgentRoles.SRE.Insructions
                + "\n\n"
                + AdvisoryPromptBoundary.Instructions);
        });

        builder.AddAIAgent(AgentRoles.QAEngineer.Name, (sp, name) =>
        {
            var chatClient = sp.GetRequiredKeyedService<IChatClient>(
                name);

            return new ChatClientAgent(
                chatClient,
                name: name,
                instructions: AgentRoles.QAEngineer.Insructions + "\n\n" + AdvisoryPromptBoundary.Instructions);
        });

        builder.AddAIAgent(AgentRoles.SoftwareEngineer.Name, (sp, name) =>
        {
            var chatClient = sp.GetRequiredKeyedService<IChatClient>(
                name);

            return new ChatClientAgent(
                chatClient,
                name: name,
                instructions: AgentRoles.SoftwareEngineer.Insructions + "\n\n" + AdvisoryPromptBoundary.Instructions);
        });

        return builder;
    }
}