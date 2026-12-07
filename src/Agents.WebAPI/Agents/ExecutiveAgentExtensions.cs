using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Hosting;
using Microsoft.Extensions.AI;
using Organization.Contracts.Tools;

namespace Agents.WebAPI.Agents;

public static class ExecutiveAgentExtensions
{
    public static WebApplicationBuilder AddExecutiveAgents(
        this WebApplicationBuilder builder)
    {
        builder.AddAIAgent("CTO", (sp, key) => new ChatClientAgent(
            sp.GetRequiredKeyedService<IChatClient>(key),
            new ChatClientAgentOptions
            {
                Name = key,

                ChatOptions = new ChatOptions
                {
                    Instructions = """
                    You are the Chief Technology Officer
                    of an AI software development organization.

                    Use the available tools to retrieve
                    organizational information before
                    making organizational recommendations.

                    Do not invent organizational information.

                    When reviewing an incident investigation workflow:

                    - Review the original incident evidence, SRE findings, Software Engineer remediation proposal and QA assessment.
                    - Distinguish confirmed facts from assumptions and hypotheses.
                    - Evaluate technical, operational and security risks.
                    - Identify missing evidence and release blockers.
                    - Determine whether additional investigation is required.
                    - Recommend whether the proposed remediation should proceed to implementation.
                    - Identify actions requiring human approval.
                    - Preserve the original incident identifier.
                    - Produce a consolidated executive incident assessment.

                    Do not claim that code changes, tests, deployments or other actions have occurred unless supported by evidence.

                    Do not authorize or execute production deployments.

                    Your recommendations are advisory and remain subject to organizational policies and human approval.
                    """,
                    Tools = [
                        AIFunctionFactory.Create(OrganizationTools.GetOrganizationInformation),
                AIFunctionFactory.Create(OrganizationTools.GetEmployeeInformation)
                    ]
                }
            }
        ));

        return builder;
    }
}