using Agents.WebAPI.Agents;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Hosting;
using Microsoft.Extensions.AI;
using Agents.WebAPI.Security;

using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Application.Services.Security;

public static class IncidentWorkflowAgents
{
    public static WebApplicationBuilder AddIncidentWorkflowAgents(
        this WebApplicationBuilder builder)
    {
        builder.AddAIAgent(AgentRoles.SRE.Name, (sp, name) =>
        {
            var chatClient =
                sp.GetRequiredKeyedService<IChatClient>(name);

            var scope =
                sp.GetRequiredService<ApprovedPilotResources>().Scope;

            var options = new ChatOptions
            {
                Instructions = AgentRoles.SRE.Insructions
                    + "\n\n"
                    + AdvisoryPromptBoundary.Instructions
                    + """

              When the website diagnostics tool is available,
              retrieve approved monitoring evidence.

              Preserve the observation and incident identifiers.
              Distinguish observed symptoms from hypotheses.
              Report missing, stale or inconclusive evidence.
              Never fabricate monitoring results.
              """
            };

            if (scope is not null &&
                sp.GetService<IWebsiteDiagnosticEvidenceReader>()
                    is not null)
            {
                options.Tools =
                [
                    new GovernedWebsiteDiagnosticsFunction(
                sp.GetRequiredKeyedService<ResourceReadGateway>(name),
                scope.WebsiteId)
                ];
            }

            return new ChatClientAgent(
                chatClient,
                new ChatClientAgentOptions
                {
                    Name = name,
                    ChatOptions = options
                });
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