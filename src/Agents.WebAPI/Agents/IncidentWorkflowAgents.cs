using Agents.WebAPI.Agents;
using Agents.WebAPI.Security;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Hosting;
using Microsoft.Extensions.AI;
using Organization.Application.Interfaces.Security;
using Organization.Application.Security;
using Organization.Application.Services.Security;
using Organization.Domain.WorkItems;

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

        builder.AddAIAgent(
            AgentRoles.QAEngineer.Name,
            (sp, name) =>
            {
                var chatClient =
                    sp.GetRequiredKeyedService<IChatClient>(name);

                var qa =
                    sp.GetService<IndependentQaService>();

                var options = new ChatOptions
                {
                    Instructions =
                        AgentRoles.QAEngineer.Insructions +
                        "\n\n" +
                        AdvisoryPromptBoundary.Instructions +
                        """

                When governed QA tools are available:

                Review the authorized remediation candidate.
                Run independent candidate validation.
                Distinguish failed, passed and unverified
                acceptance criteria.

                Never fabricate test results or claim
                validation from engineering assertions.

                Do not modify the remediation candidate
                or authorize a release.
                """
                };

                if (qa?.IsConfigured == true)
                {
                    options.Tools =
                    [
                        new GovernedQaFunction(
                    GovernedQaFunction.ReadName,
                    qa),

                new GovernedQaFunction(
                    GovernedQaFunction.ValidateName,
                    qa)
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

        builder.AddAIAgent(
            AgentRoles.SoftwareEngineer.Name,
            (sp, name) =>
            {
                var chatClient =
                    sp.GetRequiredKeyedService<IChatClient>(name);

                var scope =
                    sp.GetService<ApprovedPilotResources>()?.Scope;

                var file =
                    sp.GetService<ApprovedEngineeringFile>();

                var options = new ChatOptions
                {
                    Instructions =
                        AgentRoles.SoftwareEngineer.Insructions
                        + "\n\n"
                        + AdvisoryPromptBoundary.Instructions
                };

                if (scope is not null &&
                    file is not null &&
                    file.Scope == scope)
                {
                    var workspace =
                        sp.GetRequiredService<
                            EngineeringWorkspaceService>();

                    options.Tools =
                    [
                        new GovernedEngineeringFunction(
                    GovernedEngineeringFunction.ReadName,
                    workspace),

                new GovernedEngineeringFunction(
                    GovernedEngineeringFunction.ApplyName,
                    workspace)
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

        return builder;
    }
}